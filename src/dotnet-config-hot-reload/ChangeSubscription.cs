namespace ConfigHotReload;

/// <summary>
/// A registered <see cref="IConfigChangeNotifier{TOptions}.OnChange"/> callback.
/// Disposing it asks the owner to unregister the callback; later invocations are dropped.
/// </summary>
/// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
internal sealed class ChangeSubscription<TOptions> : IDisposable where TOptions : class
{
    private readonly Action<ConfigChangeSet<TOptions>> _callback;
    private readonly Action<ChangeSubscription<TOptions>> _unregister;
    private int _disposed;

    /// <summary>
    /// Creates a subscription that forwards change sets to <paramref name="callback"/>.
    /// </summary>
    /// <param name="callback">The user callback to invoke on each change set.</param>
    /// <param name="unregister">Delegate supplied by the owner that removes this subscription; called once on disposal.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="callback"/> or <paramref name="unregister"/> is <c>null</c>.</exception>
    public ChangeSubscription(
        Action<ConfigChangeSet<TOptions>> callback,
        Action<ChangeSubscription<TOptions>> unregister)
    {
        _callback = callback ?? throw new ArgumentNullException(nameof(callback));
        _unregister = unregister ?? throw new ArgumentNullException(nameof(unregister));
    }

    /// <summary>
    /// Forwards <paramref name="change"/> to the callback. Does nothing once the subscription has been disposed.
    /// </summary>
    /// <param name="change">The change set produced by a validated, observable reload.</param>
    public void Invoke(ConfigChangeSet<TOptions> change)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        _callback(change);
    }

    /// <summary>
    /// Disposes the subscription and asks the owner to unregister it. Safe to call multiple times;
    /// the unregister delegate runs exactly once.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _unregister(this);
    }
}
