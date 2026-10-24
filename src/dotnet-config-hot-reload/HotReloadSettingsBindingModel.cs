namespace ConfigHotReload;

/// <summary>
/// Plain binding target for <see cref="HotReloadSettings"/> keys. Its properties do not validate on assignment, so the
/// configuration binder can populate them with any value and <see cref="HotReloadSettingsValidator"/> reports violations
/// through <c>OptionsValidationException</c>, instead of the binder failing on the throwing <see cref="HotReloadSettings"/> setters.
/// </summary>
internal sealed class HotReloadSettingsBindingModel
{
    /// <summary>Bound from <c>Debounce</c>.</summary>
    public TimeSpan Debounce { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Bound from <c>KeepLastGoodOnValidationFailure</c>.</summary>
    public bool KeepLastGoodOnValidationFailure { get; set; } = true;

    /// <summary>Bound from <c>SuppressNoOpReloads</c>.</summary>
    public bool SuppressNoOpReloads { get; set; } = true;

    /// <summary>Bound from <c>MaxDiffDepth</c>.</summary>
    public int MaxDiffDepth { get; set; } = 8;

    /// <summary>Bound from <c>SensitivePaths</c>. Get-only, so the binder adds entries to this instance.</summary>
    public HashSet<string> SensitivePaths { get; } = new(StringComparer.OrdinalIgnoreCase);
}
