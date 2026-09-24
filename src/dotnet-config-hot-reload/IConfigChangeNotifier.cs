namespace ConfigHotReload;

/// <summary>
/// Publishes notifications whenever a watched options type <typeparamref name="TOptions"/>
/// has been reloaded and its new value differs from the previous one.
/// </summary>
/// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
public interface IConfigChangeNotifier<TOptions> where TOptions : class
{
    /// <summary>
    /// Registers a callback invoked with the computed diff after a successful, validated reload.
    /// The callback is never invoked when the reload produced no observable change.
    /// </summary>
    /// <param name="onChange">The callback receiving the change set.</param>
    /// <returns>A disposable that unregisters the callback.</returns>
    IDisposable OnChange(Action<ConfigChangeSet<TOptions>> onChange);
}
