namespace ConfigHotReload.Tests;

public class DelegateConfigValidatorTests
{
    private sealed class AppOptions
    {
        public string Name { get; set; } = string.Empty;
        public int Size { get; set; }
    }

    [Fact]
    public void Require_PredicateTrue_ReturnsSuccess()
    {
        var validator = DelegateConfigValidator<AppOptions>.Require(o => o.Size > 0, "Size must be positive.");

        ConfigValidationResult result = validator.Validate(new AppOptions { Size = 1 }, null);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Require_PredicateFalse_ReturnsFailWithMessage()
    {
        var validator = DelegateConfigValidator<AppOptions>.Require(o => o.Size > 0, "Size must be positive.");

        ConfigValidationResult result = validator.Validate(new AppOptions { Size = 0 }, null);

        Assert.False(result.IsValid);
        Assert.Equal(new[] { "Size must be positive." }, result.Errors);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Require_WhitespaceMessage_ThrowsAtConstruction(string message)
    {
        Assert.Throws<ArgumentException>(() =>
            DelegateConfigValidator<AppOptions>.Require(o => o.Size > 0, message));
    }

    [Fact]
    public void Require_NullMessage_ThrowsAtConstruction()
    {
        Assert.Throws<ArgumentNullException>(() =>
            DelegateConfigValidator<AppOptions>.Require(o => o.Size > 0, null!));
    }

    [Fact]
    public void Require_NullPredicate_Throws()
    {
        Assert.Throws<ArgumentNullException>(() =>
            DelegateConfigValidator<AppOptions>.Require(null!, "Size must be positive."));
    }

    [Fact]
    public void CollectErrors_EmptySequence_ReturnsSuccess()
    {
        var validator = new DelegateConfigValidator<AppOptions>(_ => Array.Empty<string>());

        ConfigValidationResult result = validator.Validate(new AppOptions(), null);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void CollectErrors_TwoMessages_ReturnsBothInOrder()
    {
        var validator = new DelegateConfigValidator<AppOptions>(_ => new[] { "Name is required.", "Size must be positive." });

        ConfigValidationResult result = validator.Validate(new AppOptions(), null);

        Assert.False(result.IsValid);
        Assert.Equal(new[] { "Name is required.", "Size must be positive." }, result.Errors);
    }

    [Fact]
    public void CollectErrors_NullSequence_ReturnsSuccess()
    {
        var validator = new DelegateConfigValidator<AppOptions>(_ => null!);

        ConfigValidationResult result = validator.Validate(new AppOptions(), null);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void CollectErrors_BlankEntries_AreDropped()
    {
        var validator = new DelegateConfigValidator<AppOptions>(_ => new[] { "a", "", null!, " " });

        ConfigValidationResult result = validator.Validate(new AppOptions(), null);

        Assert.False(result.IsValid);
        Assert.Equal(new[] { "a" }, result.Errors);
    }

    [Fact]
    public void CollectErrors_OnlyBlankEntries_ReturnsSuccess()
    {
        var validator = new DelegateConfigValidator<AppOptions>(_ => new[] { "", null!, " " });

        ConfigValidationResult result = validator.Validate(new AppOptions(), null);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void FullDelegate_ReceivesCandidateAndCurrent()
    {
        var candidate = new AppOptions { Name = "candidate", Size = 2 };
        var current = new AppOptions { Name = "current", Size = 1 };
        AppOptions? receivedCandidate = null;
        AppOptions? receivedCurrent = null;
        var validator = new DelegateConfigValidator<AppOptions>((c, cur) =>
        {
            receivedCandidate = c;
            receivedCurrent = cur;
            return ConfigValidationResult.Success;
        });

        validator.Validate(candidate, current);

        Assert.Same(candidate, receivedCandidate);
        Assert.Same(current, receivedCurrent);
    }

    [Fact]
    public void FullDelegate_ReceivesNullCurrentOnFirstLoad()
    {
        var candidate = new AppOptions { Name = "candidate", Size = 2 };
        AppOptions? receivedCandidate = null;
        AppOptions? receivedCurrent = new AppOptions();
        var validator = new DelegateConfigValidator<AppOptions>((c, cur) =>
        {
            receivedCandidate = c;
            receivedCurrent = cur;
            return ConfigValidationResult.Success;
        });

        validator.Validate(candidate, null);

        Assert.Same(candidate, receivedCandidate);
        Assert.Null(receivedCurrent);
    }

    [Fact]
    public void FullDelegate_ReturningNull_ThrowsInvalidOperationException()
    {
        var validator = new DelegateConfigValidator<AppOptions>((_, _) => null!);

        Assert.Throws<InvalidOperationException>(() => validator.Validate(new AppOptions(), null));
    }

    [Fact]
    public void Validate_NullCandidate_Throws()
    {
        var validator = new DelegateConfigValidator<AppOptions>((_, _) => ConfigValidationResult.Success);

        Assert.Throws<ArgumentNullException>(() => validator.Validate(null!, null));
    }

    [Fact]
    public void Constructors_NullDelegate_Throw()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new DelegateConfigValidator<AppOptions>((Func<AppOptions, AppOptions?, ConfigValidationResult>)null!));

        Assert.Throws<ArgumentNullException>(() =>
            new DelegateConfigValidator<AppOptions>((Func<AppOptions, IEnumerable<string>>)null!));
    }
}
