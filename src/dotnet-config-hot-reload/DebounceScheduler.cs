namespace ConfigHotReload;

/// <summary>
/// Coalesces bursts of <see cref="Trigger"/> calls into a single run of an asynchronous action.
/// The action runs once the window has elapsed with no new triggers. Runs never overlap: a trigger that
/// arrives while the action is executing schedules exactly one more run after it completes.
/// </summary>
internal sealed class DebounceScheduler : IDisposable
{
    private readonly TimeSpan _window;
    private readonly Func<CancellationToken, Task> _action;
    private readonly Action<Exception>? _onError;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();
    private readonly Timer _timer;

    private bool _armed;
    private bool _running;
    private bool _rerunRequested;
    private bool _disposed;

    // Completed exactly when nothing is armed, running or queued. Replaced with a fresh source when work appears.
    private TaskCompletionSource _idle;

    /// <summary>
    /// Initializes a new scheduler.
    /// </summary>
    /// <param name="window">Quiet period that must elapse after the last trigger before the action runs. <see cref="TimeSpan.Zero"/> runs on the next thread-pool tick.</param>
    /// <param name="action">The work to run. Receives a token that is cancelled on <see cref="Dispose"/>.</param>
    /// <param name="onError">Optional sink for exceptions thrown by <paramref name="action"/>. Exceptions are swallowed when it is <c>null</c>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="window"/> is negative.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <c>null</c>.</exception>
    public DebounceScheduler(TimeSpan window, Func<CancellationToken, Task> action, Action<Exception>? onError = null)
    {
        if (window < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), "Window must not be negative.");
        }

        _window = window;
        _action = action ?? throw new ArgumentNullException(nameof(action));
        _onError = onError;
        _timer = new Timer(OnTimer, null, Timeout.Infinite, Timeout.Infinite);

        _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _idle.SetResult();
    }

    /// <summary>
    /// Restarts the debounce window. Safe to call from any thread, including while the action is running.
    /// Calls after <see cref="Dispose"/> are ignored.
    /// </summary>
    public void Trigger()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _armed = true;
            RefreshIdleLocked();
            _timer.Change(_window, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Completes when no run is armed, in progress or queued. Already complete when idle.
    /// After <see cref="Dispose"/> it completes immediately, even if an action is still running.
    /// </summary>
    /// <param name="cancellationToken">Stops the wait without affecting the scheduler.</param>
    public Task WaitForIdleAsync(CancellationToken cancellationToken = default)
    {
        Task idle;
        lock (_gate)
        {
            idle = _idle.Task;
        }

        return idle.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Cancels any pending run and signals the action's token. An action already in progress is not awaited.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _armed = false;
            _timer.Dispose();
            RefreshIdleLocked();
        }

        _cts.Cancel();
        _cts.Dispose();
    }

    private void OnTimer(object? state)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _armed = false;

            if (_running)
            {
                // Defer until the in-flight run completes; RunAsync re-arms the window then.
                _rerunRequested = true;
                RefreshIdleLocked();
                return;
            }

            _running = true;
            RefreshIdleLocked();
        }

        _ = RunAsync();
    }

    private async Task RunAsync()
    {
        try
        {
            await _action(_cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            // Disposed mid-run: cancellation is expected, nothing to report.
        }
        catch (Exception ex)
        {
            _onError?.Invoke(ex);
        }
        finally
        {
            lock (_gate)
            {
                _running = false;

                if (_rerunRequested && !_disposed)
                {
                    _rerunRequested = false;
                    _armed = true;
                    _timer.Change(_window, Timeout.InfiniteTimeSpan);
                }

                RefreshIdleLocked();
            }
        }
    }

    /// <summary>
    /// Keeps <see cref="_idle"/> in step with the scheduler state. Must be called while holding <see cref="_gate"/>.
    /// </summary>
    private void RefreshIdleLocked()
    {
        bool busy = !_disposed && (_armed || _running || _rerunRequested);

        if (!busy)
        {
            _idle.TrySetResult();
        }
        else if (_idle.Task.IsCompleted)
        {
            _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
