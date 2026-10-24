using Microsoft.Extensions.Options;

namespace ConfigHotReload.Tests;

public class HotReloadSettingsValidatorTests
{
    private static readonly HotReloadSettingsValidator Validator = new();

    private static HotReloadSettings Unchecked(TimeSpan debounce, int maxDiffDepth, params string[] sensitivePaths)
    {
        var model = new HotReloadSettingsBindingModel { Debounce = debounce, MaxDiffDepth = maxDiffDepth };
        foreach (string path in sensitivePaths)
        {
            model.SensitivePaths.Add(path);
        }

        var settings = new HotReloadSettings();
        settings.AssignUnchecked(model);
        return settings;
    }

    [Fact]
    public void Validate_DefaultSettings_Succeeds()
    {
        ValidateOptionsResult result = Validator.Validate(null, new HotReloadSettings());

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validate_DebounceAboveFiveMinutes_Fails()
    {
        ValidateOptionsResult result = Validator.Validate(null, Unchecked(TimeSpan.FromMinutes(6), 8));

        Assert.True(result.Failed);
        Assert.Contains("Debounce", result.FailureMessage);
    }

    [Fact]
    public void Validate_NegativeDebounce_Fails()
    {
        ValidateOptionsResult result = Validator.Validate(null, Unchecked(TimeSpan.FromMilliseconds(-1), 8));

        Assert.True(result.Failed);
        Assert.Contains("Debounce", result.FailureMessage);
    }

    [Fact]
    public void Validate_MaxDiffDepthAboveLimit_Fails()
    {
        ValidateOptionsResult result = Validator.Validate(null, Unchecked(TimeSpan.Zero, 65));

        Assert.True(result.Failed);
        Assert.Contains("MaxDiffDepth", result.FailureMessage);
    }

    [Fact]
    public void Validate_BlankSensitivePath_Fails()
    {
        ValidateOptionsResult result = Validator.Validate(null, Unchecked(TimeSpan.Zero, 1, "Database.ConnectionString", "  "));

        Assert.True(result.Failed);
        Assert.Contains("SensitivePaths", result.FailureMessage);
    }

    [Fact]
    public void Validate_ReportsEveryViolation()
    {
        ValidateOptionsResult result = Validator.Validate(null, Unchecked(TimeSpan.FromMinutes(6), 0, string.Empty));

        Assert.True(result.Failed);
        Assert.Equal(3, result.Failures.Count());
    }

    [Fact]
    public void Validate_NullOptions_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => Validator.Validate(null, null!));
    }
}
