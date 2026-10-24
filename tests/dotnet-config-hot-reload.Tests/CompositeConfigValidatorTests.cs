namespace ConfigHotReload.Tests;

public class CompositeConfigValidatorTests
{
    private sealed class AppOptions
    {
        public string Name { get; set; } = string.Empty;
        public int Size { get; set; }
    }

    /// <summary>
    /// Records every invocation so tests can assert call counts and the exact arguments received.
    /// </summary>
    private sealed class RecordingValidator : IConfigValidator<AppOptions>
    {
        private readonly ConfigValidationResult _result;

        public RecordingValidator(ConfigValidationResult result) => _result = result;

        public int CallCount { get; private set; }

        public List<(AppOptions Candidate, AppOptions? Current)> Calls { get; } = new();

        public ConfigValidationResult Validate(AppOptions candidate, AppOptions? current)
        {
            CallCount++;
            Calls.Add((candidate, current));
            return _result;
        }
    }

    [Fact]
    public void Validate_EmptyComposite_ReturnsSuccess()
    {
        var composite = new CompositeConfigValidator<AppOptions>(Array.Empty<IConfigValidator<AppOptions>>());

        ConfigValidationResult result = composite.Validate(new AppOptions(), null);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Validate_AllValidatorsPass_ReturnsValidWithNoErrors()
    {
        var composite = new CompositeConfigValidator<AppOptions>(
            new RecordingValidator(ConfigValidationResult.Success),
            new RecordingValidator(ConfigValidationResult.Success));

        ConfigValidationResult result = composite.Validate(new AppOptions(), null);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Validate_OneValidatorFails_SurfacesItsErrors()
    {
        var composite = new CompositeConfigValidator<AppOptions>(
            new RecordingValidator(ConfigValidationResult.Success),
            new RecordingValidator(ConfigValidationResult.Fail("Name must not be empty.", "Size must be positive.")));

        ConfigValidationResult result = composite.Validate(new AppOptions(), null);

        Assert.False(result.IsValid);
        Assert.Equal(new[] { "Name must not be empty.", "Size must be positive." }, result.Errors);
    }

    [Fact]
    public void Validate_TwoValidatorsFail_ReportsBothInOrderWithoutShortCircuit()
    {
        var first = new RecordingValidator(ConfigValidationResult.Fail("First failed."));
        var second = new RecordingValidator(ConfigValidationResult.Fail("Second failed."));
        var composite = new CompositeConfigValidator<AppOptions>(first, second);

        ConfigValidationResult result = composite.Validate(new AppOptions(), null);

        Assert.False(result.IsValid);
        Assert.Equal(new[] { "First failed.", "Second failed." }, result.Errors);
        Assert.Equal(1, first.CallCount);
        Assert.Equal(1, second.CallCount);
    }

    [Fact]
    public void Validate_DuplicateMessagesAcrossValidators_AppearOnce()
    {
        var composite = new CompositeConfigValidator<AppOptions>(
            new RecordingValidator(ConfigValidationResult.Fail("Shared problem.", "Only in first.")),
            new RecordingValidator(ConfigValidationResult.Fail("Shared problem.", "Only in second.")));

        ConfigValidationResult result = composite.Validate(new AppOptions(), null);

        Assert.False(result.IsValid);
        Assert.Equal(new[] { "Shared problem.", "Only in first.", "Only in second." }, result.Errors);
    }

    [Fact]
    public void Validate_ForwardsCurrentUnchangedToEveryInnerValidator()
    {
        var candidate = new AppOptions { Name = "candidate", Size = 2 };
        var current = new AppOptions { Name = "current", Size = 1 };
        var first = new RecordingValidator(ConfigValidationResult.Success);
        var second = new RecordingValidator(ConfigValidationResult.Fail("Rejected."));
        var composite = new CompositeConfigValidator<AppOptions>(first, second);

        composite.Validate(candidate, current);

        Assert.Single(first.Calls);
        Assert.Single(second.Calls);
        Assert.Same(candidate, first.Calls[0].Candidate);
        Assert.Same(current, first.Calls[0].Current);
        Assert.Same(candidate, second.Calls[0].Candidate);
        Assert.Same(current, second.Calls[0].Current);
    }

    [Fact]
    public void Validate_ForwardsNullCurrentUnchangedOnFirstLoad()
    {
        var first = new RecordingValidator(ConfigValidationResult.Success);
        var second = new RecordingValidator(ConfigValidationResult.Success);
        var composite = new CompositeConfigValidator<AppOptions>(first, second);

        composite.Validate(new AppOptions(), null);

        Assert.Null(first.Calls[0].Current);
        Assert.Null(second.Calls[0].Current);
    }
}
