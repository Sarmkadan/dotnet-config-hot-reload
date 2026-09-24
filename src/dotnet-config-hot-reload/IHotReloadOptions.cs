namespace ConfigHotReload;

/// <summary>
/// Provides always-current, validated access to <typeparamref name="TOptions"/> with atomic swaps on reload.
/// Readers never observe a partially applied or invalid configuration.
/// </summary>
/// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
public interface IHotReloadOptions<TOptions> : IConfigChangeNotifier<TOptions> where TOptions : class
{
    /// <summary>Gets the currently active, validated options snapshot.</summary>
    TOptions CurrentValue { get; }

    /// <summary>Gets the monotonically increasing version of the current snapshot (starts at 1).</summary>
    long Version { get; }

    /// <summary>Gets the UTC timestamp of the last successful reload.</summary>
    DateTimeOffset LastReloadedAt { get; }

    /// <summary>
    /// Forces an immediate reload from the underlying configuration, bypassing the debounce window.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The resulting change set, or <c>null</c> if nothing changed or validation failed.</returns>
    Task<ConfigChangeSet<TOptions>?> ReloadAsync(CancellationToken cancellationToken = default);
}
