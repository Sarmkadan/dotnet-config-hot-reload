namespace ConfigHotReload;

/// <summary>
/// Tunables controlling how <see cref="HotReloadOptionsMonitor{TOptions}"/> reacts to configuration changes.
/// </summary>
public sealed class HotReloadSettings
{
    private static readonly TimeSpan MaxDebounce = TimeSpan.FromMinutes(5);
    private const int MinDiffDepth = 1;
    private const int MaxDiffDepthLimit = 64;

    private TimeSpan _debounce = TimeSpan.FromMilliseconds(250);
    private int _maxDiffDepth = 8;

    /// <summary>
    /// Debounce window applied to bursts of file-system change tokens. Must be between
    /// <see cref="TimeSpan.Zero"/> and 5 minutes, inclusive. Default: 250 ms.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative or greater than 5 minutes.</exception>
    public TimeSpan Debounce
    {
        get => _debounce;
        set => _debounce = ValidateDebounce(value);
    }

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
    /// Maximum recursion depth for the diff engine when walking nested option objects.
    /// Must be between 1 and 64, inclusive. Default: 8.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1 or greater than 64.</exception>
    public int MaxDiffDepth
    {
        get => _maxDiffDepth;
        set => _maxDiffDepth = ValidateMaxDiffDepth(value);
    }

    /// <summary>
    /// Property paths (dotted) whose values are masked in change notifications, e.g. connection strings.
    /// </summary>
    public HashSet<string> SensitivePaths { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Re-checks all invariants of this instance and returns it unchanged. Setters already validate on assignment;
    /// call this after options binding or other bulk population to fail fast on an invalid configuration.
    /// </summary>
    /// <returns>This instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An invariant is violated.</exception>
    public HotReloadSettings Validate()
    {
        ValidateDebounce(_debounce);
        ValidateMaxDiffDepth(_maxDiffDepth);
        return this;
    }

    /// <summary>
    /// Copies bound values without invariant checks. Used by the options pipeline so that an invalid section reaches
    /// <see cref="HotReloadSettingsValidator"/> and fails there, rather than throwing from a setter during binding.
    /// </summary>
    /// <param name="source">The bound values to copy.</param>
    internal void AssignUnchecked(HotReloadSettingsBindingModel source)
    {
        _debounce = source.Debounce;
        KeepLastGoodOnValidationFailure = source.KeepLastGoodOnValidationFailure;
        SuppressNoOpReloads = source.SuppressNoOpReloads;
        _maxDiffDepth = source.MaxDiffDepth;

        SensitivePaths.Clear();
        SensitivePaths.UnionWith(source.SensitivePaths);
    }

    private static TimeSpan ValidateDebounce(TimeSpan value)
    {
        if (value < TimeSpan.Zero || value > MaxDebounce)
        {
            throw new ArgumentOutOfRangeException(nameof(Debounce), value, "Debounce must be between TimeSpan.Zero and 5 minutes, inclusive.");
        }

        return value;
    }

    private static int ValidateMaxDiffDepth(int value)
    {
        if (value < MinDiffDepth || value > MaxDiffDepthLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxDiffDepth), value, "MaxDiffDepth must be between 1 and 64, inclusive.");
        }

        return value;
    }
}
