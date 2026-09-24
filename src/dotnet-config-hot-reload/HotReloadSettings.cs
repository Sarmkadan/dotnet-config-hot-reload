namespace ConfigHotReload;

/// <summary>
/// Tunables controlling how <see cref="HotReloadOptionsMonitor{TOptions}"/> reacts to configuration changes.
/// </summary>
public sealed class HotReloadSettings
{
    /// <summary>
    /// Debounce window applied to bursts of file-system change tokens. Default: 250 ms.
    /// </summary>
    public TimeSpan Debounce { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// When <c>true</c>, a validation failure on reload is logged and the previous snapshot stays active.
    /// When <c>false</c>, the failure is surfaced as an exception from <see cref="IHotReloadOptions{TOptions}.ReloadAsync"/>.
    /// Default: <c>true</c>.
    /// </summary>
    public bool KeepLastGoodOnValidationFailure { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, reloads that produce no property-level diff do not bump the version or fire notifications.
    /// Default: <c>true</c>.
    /// </summary>
    public bool SuppressNoOpReloads { get; set; } = true;

    /// <summary>
    /// Maximum recursion depth for the diff engine when walking nested option objects. Default: 8.
    /// </summary>
    public int MaxDiffDepth { get; set; } = 8;

    /// <summary>
    /// Property paths (dotted) whose values are masked in change notifications, e.g. connection strings.
    /// </summary>
    public HashSet<string> SensitivePaths { get; } = new(StringComparer.OrdinalIgnoreCase);
}
