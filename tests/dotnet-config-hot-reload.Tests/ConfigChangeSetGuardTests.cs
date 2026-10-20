using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class ConfigChangeSetGuardTests
{
    private sealed class TestOptions
    {
        public string Name { get; set; } = "test";
    }

    private static readonly TestOptions ValidPrev = new() { Name = "prev" };
    private static readonly TestOptions ValidCurr = new() { Name = "curr" };
    private static readonly IReadOnlyList<ConfigPropertyChange> ValidChanges =
        [new ConfigPropertyChange("Name", "prev", "curr")];

    // --- ConfigChangeSet<TOptions> guards ---

    [Fact]
    public void ConfigChangeSet_HappyPath_Constructs()
    {
        var cs = new ConfigChangeSet<TestOptions>(ValidPrev, ValidCurr, 1, ValidChanges, DateTimeOffset.UtcNow);

        Assert.Same(ValidPrev, cs.Previous);
        Assert.Same(ValidCurr, cs.Current);
        Assert.Equal(1, cs.Version);
        Assert.Same(ValidChanges, cs.Changes);
    }

    [Fact]
    public void ConfigChangeSet_NullPrevious_Throws()
    {
        var ex = Assert.Throws<ArgumentNullException>(
            () => new ConfigChangeSet<TestOptions>(null!, ValidCurr, 1, ValidChanges, DateTimeOffset.UtcNow));
        Assert.Equal("Previous", ex.ParamName);
    }

    [Fact]
    public void ConfigChangeSet_NullCurrent_Throws()
    {
        var ex = Assert.Throws<ArgumentNullException>(
            () => new ConfigChangeSet<TestOptions>(ValidPrev, null!, 1, ValidChanges, DateTimeOffset.UtcNow));
        Assert.Equal("Current", ex.ParamName);
    }

    [Fact]
    public void ConfigChangeSet_NullChanges_Throws()
    {
        var ex = Assert.Throws<ArgumentNullException>(
            () => new ConfigChangeSet<TestOptions>(ValidPrev, ValidCurr, 1, null!, DateTimeOffset.UtcNow));
        Assert.Equal("Changes", ex.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-100)]
    public void ConfigChangeSet_VersionLessThan1_Throws(long version)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(
            () => new ConfigChangeSet<TestOptions>(ValidPrev, ValidCurr, version, ValidChanges, DateTimeOffset.UtcNow));
        Assert.Equal("Version", ex.ParamName);
    }

    // --- ConfigPropertyChange guards ---

    [Fact]
    public void ConfigPropertyChange_HappyPath_Constructs()
    {
        var change = new ConfigPropertyChange("Database.Pool.MaxSize", 10, 20);

        Assert.Equal("Database.Pool.MaxSize", change.Path);
        Assert.Equal(10, change.OldValue);
        Assert.Equal(20, change.NewValue);
    }

    [Fact]
    public void ConfigPropertyChange_NullPath_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => new ConfigPropertyChange(null!, "old", "new"));
        Assert.Equal("Path", ex.ParamName);
    }

    [Fact]
    public void ConfigPropertyChange_EmptyPath_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => new ConfigPropertyChange("", "old", "new"));
        Assert.Equal("Path", ex.ParamName);
    }

    [Fact]
    public void ConfigPropertyChange_WhitespacePath_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => new ConfigPropertyChange("   ", "old", "new"));
        Assert.Equal("Path", ex.ParamName);
    }

    // --- ConfigValidationResult.Fail guards ---

    [Fact]
    public void Fail_HappyPath_CreatesFailedResult()
    {
        var result = ConfigValidationResult.Fail("something went wrong");

        Assert.False(result.IsValid);
        Assert.Single(result.Errors);
        Assert.Equal("something went wrong", result.Errors[0]);
    }

    [Fact]
    public void Fail_MultipleErrors_AllPresent()
    {
        var result = ConfigValidationResult.Fail("err1", "err2", "err3");

        Assert.False(result.IsValid);
        Assert.Equal(3, result.Errors.Count);
    }

    [Fact]
    public void Fail_NullArray_Throws()
    {
        Assert.Throws<ArgumentNullException>(
            () => ConfigValidationResult.Fail(null!));
    }

    [Fact]
    public void Fail_EmptyArray_Throws()
    {
        Assert.Throws<ArgumentException>(
            () => ConfigValidationResult.Fail());
    }

    [Fact]
    public void Fail_NullMessage_Throws()
    {
        Assert.Throws<ArgumentException>(
            () => ConfigValidationResult.Fail("valid", null!));
    }

    [Fact]
    public void Fail_WhitespaceMessage_Throws()
    {
        Assert.Throws<ArgumentException>(
            () => ConfigValidationResult.Fail("valid", "  "));
    }
}
