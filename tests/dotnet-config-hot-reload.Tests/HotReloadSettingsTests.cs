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

    [Fact]
    public void Debounce_Negative_Throws()
    {
        var s = new HotReloadSettings();

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => s.Debounce = TimeSpan.FromMilliseconds(-1));

        Assert.Equal("Debounce", ex.ParamName);
    }

    [Fact]
    public void Debounce_AboveFiveMinutes_Throws()
    {
        var s = new HotReloadSettings();

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => s.Debounce = TimeSpan.FromMinutes(5) + TimeSpan.FromTicks(1));

        Assert.Equal("Debounce", ex.ParamName);
    }

    [Fact]
    public void Debounce_BoundaryValues_AreAccepted()
    {
        var s = new HotReloadSettings();

        s.Debounce = TimeSpan.Zero;
        Assert.Equal(TimeSpan.Zero, s.Debounce);

        s.Debounce = TimeSpan.FromMinutes(5);
        Assert.Equal(TimeSpan.FromMinutes(5), s.Debounce);
    }

    [Fact]
    public void Debounce_InvalidValue_LeavesPreviousValueUnchanged()
    {
        var s = new HotReloadSettings { Debounce = TimeSpan.FromSeconds(1) };

        Assert.Throws<ArgumentOutOfRangeException>(() => s.Debounce = TimeSpan.FromSeconds(-1));

        Assert.Equal(TimeSpan.FromSeconds(1), s.Debounce);
    }

    [Fact]
    public void MaxDiffDepth_Zero_Throws()
    {
        var s = new HotReloadSettings();

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => s.MaxDiffDepth = 0);

        Assert.Equal("MaxDiffDepth", ex.ParamName);
    }

    [Fact]
    public void MaxDiffDepth_OutOfRange_Throws()
    {
        var s = new HotReloadSettings();

        Assert.Throws<ArgumentOutOfRangeException>(() => s.MaxDiffDepth = -1);
        Assert.Throws<ArgumentOutOfRangeException>(() => s.MaxDiffDepth = 65);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    public void MaxDiffDepth_BoundaryValues_AreAccepted(int depth)
    {
        var s = new HotReloadSettings { MaxDiffDepth = depth };

        Assert.Equal(depth, s.MaxDiffDepth);
    }

    [Fact]
    public void Validate_DefaultInstance_ReturnsSameInstance()
    {
        var s = new HotReloadSettings();

        Assert.Same(s, s.Validate());
    }

    [Fact]
    public void Validate_BoundaryValues_DoNotThrow()
    {
        var s = new HotReloadSettings { Debounce = TimeSpan.Zero, MaxDiffDepth = 64 };

        Assert.Same(s, s.Validate());
    }
}
