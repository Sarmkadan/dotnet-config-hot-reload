using Microsoft.Extensions.Options;

namespace ConfigHotReload;

/// <summary>
/// Validates a bound <see cref="HotReloadSettings"/> instance through the standard options pipeline.
/// Checks <see cref="HotReloadSettings.Debounce"/> (0 to 5 minutes, inclusive), <see cref="HotReloadSettings.MaxDiffDepth"/>
/// (1 to 64, inclusive) and rejects blank entries in <see cref="HotReloadSettings.SensitivePaths"/>.
/// </summary>
public sealed class HotReloadSettingsValidator : IValidateOptions<HotReloadSettings>
{
    private static readonly TimeSpan MaxDebounce = TimeSpan.FromMinutes(5);
    private const int MinDiffDepth = 1;
    private const int MaxDiffDepthLimit = 64;

    /// <summary>
    /// Validates <paramref name="options"/> and collects every violated invariant into the failure message.
    /// </summary>
    /// <param name="name">The options instance name. Not used by this validator.</param>
    /// <param name="options">The bound settings to check.</param>
    /// <returns><see cref="ValidateOptionsResult.Success"/> when all invariants hold; otherwise a failed result.</returns>
    public ValidateOptionsResult Validate(string? name, HotReloadSettings options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];

        if (options.Debounce < TimeSpan.Zero || options.Debounce > MaxDebounce)
        {
            failures.Add($"{nameof(HotReloadSettings.Debounce)} must be between 00:00:00 and 00:05:00, inclusive. Actual: {options.Debounce}.");
        }

        if (options.MaxDiffDepth < MinDiffDepth || options.MaxDiffDepth > MaxDiffDepthLimit)
        {
            failures.Add($"{nameof(HotReloadSettings.MaxDiffDepth)} must be between {MinDiffDepth} and {MaxDiffDepthLimit}, inclusive. Actual: {options.MaxDiffDepth}.");
        }

        if (options.SensitivePaths.Any(string.IsNullOrWhiteSpace))
        {
            failures.Add($"{nameof(HotReloadSettings.SensitivePaths)} must not contain blank entries.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
