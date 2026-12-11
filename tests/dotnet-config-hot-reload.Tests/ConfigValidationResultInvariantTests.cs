using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class ConfigValidationResultInvariantTests
{
    [Fact]
    public void Constructor_InvalidWithoutErrors_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => new ConfigValidationResult(false, Array.Empty<string>()));
        Assert.Equal("Errors", ex.ParamName);
    }

    [Fact]
    public void Constructor_ValidWithErrors_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => new ConfigValidationResult(true, ["boom"]));
        Assert.Equal("Errors", ex.ParamName);
    }

    [Fact]
    public void Constructor_NullErrors_ThrowsArgumentNullException()
    {
        var ex = Assert.Throws<ArgumentNullException>(
            () => new ConfigValidationResult(false, null!));
        Assert.Equal("Errors", ex.ParamName);
    }

    [Fact]
    public void Constructor_BlankErrorEntry_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => new ConfigValidationResult(false, ["valid", "   "]));
        Assert.Equal("Errors", ex.ParamName);
        Assert.Contains("index 1", ex.Message);
    }

    [Fact]
    public void Constructor_InvalidWithErrors_Succeeds()
    {
        var result = new ConfigValidationResult(false, ["Size is negative."]);

        Assert.False(result.IsValid);
        Assert.Equal("Size is negative.", Assert.Single(result.Errors));
    }

    [Fact]
    public void Constructor_ValidWithEmptyErrors_Succeeds()
    {
        var result = new ConfigValidationResult(true, Array.Empty<string>());

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Fail_CallerMutatesArrayAfterwards_ResultIsUnaffected()
    {
        var arr = new[] { "a" };
        var result = ConfigValidationResult.Fail(arr);

        arr[0] = "";

        Assert.Equal("a", result.Errors[0]);
    }

    [Fact]
    public void Success_IsValidWithNoErrors()
    {
        Assert.True(ConfigValidationResult.Success.IsValid);
        Assert.Empty(ConfigValidationResult.Success.Errors);
    }
}
