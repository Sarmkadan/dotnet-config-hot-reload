using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;

namespace ConfigHotReload;

/// <summary>
/// Default <see cref="IHotReloadOptions{TOptions}"/> implementation. Binds <typeparamref name="TOptions"/>
/// from an <see cref="IConfiguration"/> section, watches its reload token, validates candidates,
/// computes a property diff and atomically swaps the active snapshot.
/// </summary>
/// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
public sealed class HotReloadOptionsMonitor<TOptions> : IHotReloadOptions<TOptions>, IDisposable
    where TOptions : class, new()
{
    private readonly IConfiguration _section;
    private readonly IConfigValidator<TOptions>? _validator;
    private readonly HotReloadSettings _settings;
    private readonly object _subscribersLock = new();
    private readonly List<ChangeSubscription<TOptions>> _subscribers = new();
    private readonly object _reloadLock = new();
    private readonly DebounceScheduler _debounce;
    private readonly IDisposable _reloadTokenRegistration;

    // Single source for CurrentValue, Version and LastReloadedAt: one read yields one consistent snapshot.
    private volatile ConfigSnapshot<TOptions> _snapshot;
    private int _disposed;

    // Delivery ordering: change sets are published one version at a time, starting at 2 (the initial snapshot is 1).
    private readonly object _publishGate = new();
    private long _nextPublishVersion = 2;
    private int _publishingThreadId;
    private Queue<ConfigChangeSet<TOptions>>? _reentrantQueue;

    /// <summary>
    /// Creates a monitor bound to <paramref name="section"/>.
    /// </summary>
    /// <param name="section">The configuration section to bind.</param>
    /// <param name="settings">Reload tunables; defaults are used when <c>null</c>.</param>
    /// <param name="validator">Optional validator applied to every candidate before promotion.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="section"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="settings"/> violates an invariant, e.g. <c>MaxDiffDepth</c> is less than 1.</exception>
    public HotReloadOptionsMonitor(
        IConfiguration section,
        HotReloadSettings? settings = null,
        IConfigValidator<TOptions>? validator = null)
    {
        _section = section ?? throw new ArgumentNullException(nameof(section));
        _settings = (settings ?? new HotReloadSettings()).Validate();
        _validator = validator;
        _snapshot = LoadInitial();

        _debounce = new DebounceScheduler(_settings.Debounce, ct => ReloadAsync(ct), OnDebouncedReloadFailed);
        _reloadTokenRegistration = ChangeToken.OnChange(() => _section.GetReloadToken(), OnTokenFired);
    }

    /// <summary>
    /// Raised when a debounced reload fails, for example when the validator rejects the candidate and
    /// <see cref="HotReloadSettings.KeepLastGoodOnValidationFailure"/> is <c>false</c>, or when binding throws.
    /// The exception is not rethrown; the previous snapshot stays active.
    /// </summary>
    public event EventHandler<Exception>? ReloadFailed;

    /// <inheritdoc />
    public TOptions CurrentValue => _snapshot.Value;

    /// <inheritdoc />
    public long Version => _snapshot.Version;

    /// <inheritdoc />
    public DateTimeOffset LastReloadedAt => _snapshot.Timestamp;

    /// <summary>
    /// Binds the first snapshot. There is no last-good value to fall back to, so an invalid candidate is fatal.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when the validator rejects the initial candidate.</exception>
    private ConfigSnapshot<TOptions> LoadInitial()
    {
        TOptions candidate = _section.Get<TOptions>() ?? new TOptions();

        ConfigValidationResult? result = _validator?.Validate(candidate, null);
        if (result is { IsValid: false })
        {
            throw new InvalidOperationException(
                "Initial configuration is invalid: " + string.Join("; ", result.Errors));
        }

        return ConfigSnapshot<TOptions>.Initial(candidate, DateTimeOffset.UtcNow);
    }

    /// <inheritdoc />
    /// <exception cref="ObjectDisposedException">Thrown when the monitor has been disposed.</exception>
    public IDisposable OnChange(Action<ConfigChangeSet<TOptions>> onChange)
    {
        ArgumentNullException.ThrowIfNull(onChange);

        var subscription = new ChangeSubscription<TOptions>(onChange, Unregister);
        lock (_subscribersLock)
        {
            // Checked under the subscribers lock: Dispose sets the flag before it clears the list, so a
            // subscription can never be added after the list has been cleared.
            ThrowIfDisposed();
            _subscribers.Add(subscription);
        }

        return subscription;
    }

    /// <summary>
    /// Throws <see cref="ObjectDisposedException"/> once <see cref="Dispose"/> has started.
    /// </summary>
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

    private void Unregister(ChangeSubscription<TOptions> subscription)
    {
        lock (_subscribersLock)
        {
            _subscribers.Remove(subscription);
        }
    }

    /// <summary>
    /// Delivers <paramref name="change"/> to every current subscriber, one version at a time, so subscribers see
    /// change sets in version order even when reloads race on different threads. A call made from inside a
    /// subscriber is queued and delivered after the change set being delivered has reached all subscribers.
    /// A throwing subscriber does not stop the others; all failures of the change sets this call delivers are
    /// rethrown as one <see cref="AggregateException"/> afterwards.
    /// </summary>
    private void Publish(ConfigChangeSet<TOptions> change)
    {
        int threadId = Environment.CurrentManagedThreadId;
        lock (_publishGate)
        {
            if (_publishingThreadId == threadId)
            {
                _reentrantQueue ??= new Queue<ConfigChangeSet<TOptions>>();
                _reentrantQueue.Enqueue(change);
                return;
            }
        }

        // Change sets are queued in commit order. A reload queued while a change set is delivered may have a
        // higher version than one still being committed on another thread, so each queued change set waits for
        // its own turn instead of being delivered straight away.
        var pending = new Queue<ConfigChangeSet<TOptions>>();
        pending.Enqueue(change);
        List<Exception>? errors = null;

        while (pending.Count > 0)
        {
            ConfigChangeSet<TOptions> current = pending.Dequeue();
            lock (_publishGate)
            {
                while (current.Version != _nextPublishVersion)
                {
                    Monitor.Wait(_publishGate);
                }

                _publishingThreadId = threadId;
            }

            try
            {
                ChangeSubscription<TOptions>[] snapshot;
                lock (_subscribersLock)
                {
                    snapshot = _subscribers.ToArray();
                }

                foreach (var subscription in snapshot)
                {
                    try
                    {
                        subscription.Invoke(current);
                    }
                    catch (Exception ex)
                    {
                        errors ??= new List<Exception>();
                        errors.Add(ex);
                    }
                }
            }
            finally
            {
                // Runs even if delivery fails, so a throwing subscriber cannot stall later versions.
                lock (_publishGate)
                {
                    _nextPublishVersion = current.Version + 1;
                    _publishingThreadId = 0;
                    while (_reentrantQueue is { Count: > 0 })
                    {
                        pending.Enqueue(_reentrantQueue.Dequeue());
                    }

                    Monitor.PulseAll(_publishGate);
                }
            }
        }

        if (errors is not null)
        {
            throw new AggregateException("One or more OnChange subscribers threw an exception.", errors);
        }
    }

    /// <summary>
    /// Binds a candidate, validates it, diffs it against the active snapshot and, if anything changed, swaps it in
    /// and notifies subscribers. Reloads are serialized, so each diff is taken against the snapshot it replaces.
    /// Subscribers run outside the reload lock, so a subscriber may call back into the monitor.
    /// </summary>
    /// <exception cref="ObjectDisposedException">Thrown when the monitor has been disposed.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled before binding.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the validator rejects the candidate and <see cref="HotReloadSettings.KeepLastGoodOnValidationFailure"/> is <c>false</c>.
    /// </exception>
    /// <exception cref="AggregateException">
    /// Thrown after the swap when one or more subscribers threw. The new snapshot is already active.
    /// </exception>
    public Task<ConfigChangeSet<TOptions>?> ReloadAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        ConfigChangeSet<TOptions>? change = ReloadCore();
        if (change is not null)
        {
            Publish(change);
        }

        return Task.FromResult(change);
    }

    /// <summary>
    /// Completes when no debounced reload is pending or running. Manual <see cref="ReloadAsync"/> calls are not
    /// tracked, because they are not debounced. Intended for tests and shutdown sequencing.
    /// </summary>
    /// <param name="cancellationToken">Stops the wait. The debounced reload itself is not cancelled.</param>
    public Task WaitForPendingReloadAsync(CancellationToken cancellationToken = default) =>
        _debounce.WaitForIdleAsync(cancellationToken);

    /// <summary>
    /// Reload-token callback. Only restarts the debounce window; the reload itself runs later on the scheduler.
    /// </summary>
    private void OnTokenFired() => _debounce.Trigger();

    /// <summary>
    /// Routes a failure from the debounced path to <see cref="ReloadFailed"/>, so it cannot crash the process.
    /// </summary>
    private void OnDebouncedReloadFailed(Exception exception)
    {
        // A reload that was already running when Dispose was called may hit the disposed check. That is expected.
        if (Volatile.Read(ref _disposed) != 0 && exception is ObjectDisposedException)
        {
            return;
        }

        ReloadFailed?.Invoke(this, exception);
    }

    /// <summary>
    /// Runs bind, validate, diff and swap under <see cref="_reloadLock"/>. Returns the change set to publish,
    /// or <c>null</c> when the candidate was rejected or was a suppressed no-op.
    /// </summary>
    private ConfigChangeSet<TOptions>? ReloadCore()
    {
        lock (_reloadLock)
        {
            // Re-checked under the lock: Dispose takes this lock after setting the flag, so a reload that gets
            // here after Dispose started must not swap the snapshot.
            ThrowIfDisposed();

            ConfigSnapshot<TOptions> active = _snapshot;
            TOptions candidate = _section.Get<TOptions>() ?? new TOptions();

            if (_validator is not null)
            {
                ConfigValidationResult result = _validator.Validate(candidate, active.Value);
                if (!result.IsValid)
                {
                    if (_settings.KeepLastGoodOnValidationFailure)
                    {
                        return null;
                    }

                    throw new InvalidOperationException(
                        "Reloaded configuration is invalid: " + string.Join("; ", result.Errors));
                }
            }

            IReadOnlyList<ConfigPropertyChange> changes =
                ConfigDiffEngine.Diff(active.Value, candidate, _settings.MaxDiffDepth);

            if (changes.Count == 0 && _settings.SuppressNoOpReloads)
            {
                return null;
            }

            ConfigSnapshot<TOptions> next = active.Next(candidate, DateTimeOffset.UtcNow);
            _snapshot = next;

            return new ConfigChangeSet<TOptions>(
                active.Value,
                next.Value,
                next.Version,
                SensitiveValueMasker.Apply(changes, _settings.SensitivePaths),
                next.Timestamp);
        }
    }

    /// <summary>
    /// Stops the monitor. Waits for an in-flight reload to finish, then releases the change-token registration,
    /// the debounce scheduler and all <see cref="OnChange"/> subscribers. Afterwards <see cref="ReloadAsync"/> and
    /// <see cref="OnChange"/> throw <see cref="ObjectDisposedException"/>, while <see cref="CurrentValue"/>,
    /// <see cref="Version"/> and <see cref="LastReloadedAt"/> keep returning the last snapshot.
    /// Safe to call more than once.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        // Taking the lock waits for a reload that was already inside ReloadCore; later ones see the flag.
        lock (_reloadLock)
        {
        }

        _reloadTokenRegistration.Dispose();
        _debounce.Dispose();

        lock (_subscribersLock)
        {
            _subscribers.Clear();
        }
    }
}
