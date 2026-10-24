using Microsoft.Extensions.Configuration;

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

    /// <summary>
    /// Creates a monitor bound to <paramref name="section"/>.
    /// </summary>
    /// <param name="section">The configuration section to bind.</param>
    /// <param name="settings">Reload tunables; defaults are used when <c>null</c>.</param>
    /// <param name="validator">Optional validator applied to every candidate before promotion.</param>
    public HotReloadOptionsMonitor(
        IConfiguration section,
        HotReloadSettings? settings = null,
        IConfigValidator<TOptions>? validator = null)
    {
        _section = section ?? throw new ArgumentNullException(nameof(section));
        _settings = settings ?? new HotReloadSettings();
        _validator = validator;
    }

    /// <inheritdoc />
    public TOptions CurrentValue => throw new NotImplementedException();

    /// <inheritdoc />
    public long Version => throw new NotImplementedException();

    /// <inheritdoc />
    public DateTimeOffset LastReloadedAt => throw new NotImplementedException();

    /// <inheritdoc />
    public IDisposable OnChange(Action<ConfigChangeSet<TOptions>> onChange)
    {
        ArgumentNullException.ThrowIfNull(onChange);

        var subscription = new ChangeSubscription<TOptions>(onChange, Unregister);
        lock (_subscribersLock)
        {
            _subscribers.Add(subscription);
        }

        return subscription;
    }

    private void Unregister(ChangeSubscription<TOptions> subscription)
    {
        lock (_subscribersLock)
        {
            _subscribers.Remove(subscription);
        }
    }

    /// <summary>
    /// Notifies every current subscriber of <paramref name="change"/>. A throwing subscriber does not stop the
    /// others; all failures are collected and rethrown as one <see cref="AggregateException"/> afterwards.
    /// </summary>
    private void Publish(ConfigChangeSet<TOptions> change)
    {
        ChangeSubscription<TOptions>[] snapshot;
        lock (_subscribersLock)
        {
            snapshot = _subscribers.ToArray();
        }

        List<Exception>? errors = null;
        foreach (var subscription in snapshot)
        {
            try
            {
                subscription.Invoke(change);
            }
            catch (Exception ex)
            {
                errors ??= new List<Exception>();
                errors.Add(ex);
            }
        }

        if (errors is not null)
        {
            throw new AggregateException("One or more OnChange subscribers threw an exception.", errors);
        }
    }

    /// <inheritdoc />
    public Task<ConfigChangeSet<TOptions>?> ReloadAsync(CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        throw new NotImplementedException();
    }
}
