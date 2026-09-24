using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class HotReloadSettingsTests
{
    [Fact]
    public void Defaults_AreSane()
    {
        var s = new HotReloadSettings();

        Assert.Equal(TimeSpan.FromMilliseconds(250), s.Debounce);
        Assert.True(s.KeepLastGoodOnValidationFailure);
        Assert.True(s.SuppressNoOpReloads);
        Assert.Equal(8, s.MaxDiffDepth);
        Assert.Empty(s.SensitivePaths);
    }

    [Fact]
    public void ValidationResult_Fail_CarriesErrors()
    {
        var r = ConfigValidationResult.Fail("a", "b");

        Assert.False(r.IsValid);
        Assert.Equal(2, r.Errors.Count);
        Assert.True(ConfigValidationResult.Success.IsValid);
    }
}
