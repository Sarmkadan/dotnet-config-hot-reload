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

    private bool _running;
    private bool _rerunRequested;
    private bool _disposed;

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

            _timer.Change(_window, Timeout.InfiniteTimeSpan);
        }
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
            _timer.Dispose();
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

            if (_running)
            {
                // Defer until the in-flight run completes; RunAsync re-arms the window then.
                _rerunRequested = true;
                return;
            }

            _running = true;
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
                    _timer.Change(_window, Timeout.InfiniteTimeSpan);
                }
            }
        }
    }
}
