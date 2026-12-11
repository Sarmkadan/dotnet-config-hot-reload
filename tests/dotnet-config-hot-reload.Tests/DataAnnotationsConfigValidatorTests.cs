using System.ComponentModel.DataAnnotations;

namespace ConfigHotReload.Tests;

public class DataAnnotationsConfigValidatorTests
{
    private sealed class DatabaseOptions
    {
        [Required]
        public string? ConnectionString { get; set; } = "Server=localhost";

        public PoolOptions Pool { get; set; } = new();
    }

    private sealed class PoolOptions
    {
        [Range(1, 500)]
        public int MaxSize { get; set; } = 10;
    }

    private sealed class Node
    {
        [Required]
        public string? Name { get; set; } = "node";

        public Node? Next { get; set; }
    }

    private sealed class MemberlessValidatableOptions : IValidatableObject
    {
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            yield return new ValidationResult("Custom rule failed");
        }
    }

    private sealed class TwoMemberValidatableOptions : IValidatableObject
    {
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            yield return new ValidationResult("Pair rule failed", ["A", "B"]);
        }
    }

    private sealed class ValidatableHolder
    {
        public MemberlessValidatableOptions Pool { get; set; } = new();
    }

    private sealed class EmptyMessageAttribute : ValidationAttribute
    {
        protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
        {
            return new ValidationResult("");
        }
    }

    private sealed class EmptyMessageOptions
    {
        [EmptyMessage]
        public string? Value { get; set; } = "value";
    }

    [Fact]
    public void Validate_ValidGraph_ReturnsSharedSuccessInstance()
    {
        var validator = new DataAnnotationsConfigValidator<DatabaseOptions>();

        ConfigValidationResult result = validator.Validate(new DatabaseOptions(), null);

        Assert.Same(ConfigValidationResult.Success, result);
    }

    [Fact]
    public void Validate_TopLevelRequiredMissing_PrefixesMemberName()
    {
        var validator = new DataAnnotationsConfigValidator<DatabaseOptions>();
        var candidate = new DatabaseOptions { ConnectionString = null };

        ConfigValidationResult result = validator.Validate(candidate, null);

        Assert.False(result.IsValid);
        string error = Assert.Single(result.Errors);
        Assert.StartsWith("ConnectionString: ", error);
    }

    [Fact]
    public void Validate_NestedRangeViolation_PrefixesDottedPath()
    {
        var validator = new DataAnnotationsConfigValidator<DatabaseOptions>();
        var candidate = new DatabaseOptions { Pool = new PoolOptions { MaxSize = 0 } };

        ConfigValidationResult result = validator.Validate(candidate, null);

        Assert.False(result.IsValid);
        Assert.Equal(
            ["Pool.MaxSize: The field MaxSize must be between 1 and 500."],
            result.Errors);
    }

    [Fact]
    public void Validate_RecurseFalse_IgnoresNestedViolations()
    {
        var validator = new DataAnnotationsConfigValidator<DatabaseOptions>(recurse: false);
        var candidate = new DatabaseOptions { Pool = new PoolOptions { MaxSize = 0 } };

        ConfigValidationResult result = validator.Validate(candidate, null);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Validate_MaxDepthZero_ValidatesRootOnly()
    {
        var validator = new DataAnnotationsConfigValidator<DatabaseOptions>(maxDepth: 0);
        var candidate = new DatabaseOptions
        {
            ConnectionString = null,
            Pool = new PoolOptions { MaxSize = 0 },
        };

        ConfigValidationResult result = validator.Validate(candidate, null);

        string error = Assert.Single(result.Errors);
        Assert.StartsWith("ConnectionString: ", error);
    }

    [Fact]
    public void Validate_CyclicGraph_TerminatesAndReportsOnce()
    {
        var validator = new DataAnnotationsConfigValidator<Node>();
        var node = new Node { Name = null };
        node.Next = node;

        ConfigValidationResult result = validator.Validate(node, null);

        Assert.False(result.IsValid);
        Assert.Single(result.Errors);
    }

    [Fact]
    public void Validate_ValidatableObjectWithoutMemberNames_TopLevelHasNoPrefix()
    {
        var validator = new DataAnnotationsConfigValidator<MemberlessValidatableOptions>();

        ConfigValidationResult result = validator.Validate(new MemberlessValidatableOptions(), null);

        Assert.Equal(["Custom rule failed"], result.Errors);
    }

    [Fact]
    public void Validate_NestedValidatableObjectWithoutMemberNames_UsesNestedPathAsPrefix()
    {
        var validator = new DataAnnotationsConfigValidator<ValidatableHolder>();

        ConfigValidationResult result = validator.Validate(new ValidatableHolder(), null);

        Assert.Equal(["Pool: Custom rule failed"], result.Errors);
    }

    [Fact]
    public void Validate_TwoMemberNames_AreJoinedWithComma()
    {
        var validator = new DataAnnotationsConfigValidator<TwoMemberValidatableOptions>();

        ConfigValidationResult result = validator.Validate(new TwoMemberValidatableOptions(), null);

        Assert.Equal(["A,B: Pair rule failed"], result.Errors);
    }

    [Fact]
    public void Validate_BlankAttributeMessage_UsesFrameworkDefaultMessage()
    {
        var validator = new DataAnnotationsConfigValidator<EmptyMessageOptions>();

        ConfigValidationResult result = validator.Validate(new EmptyMessageOptions(), null);

        Assert.Equal(["The field Value is invalid."], result.Errors);
    }

    [Fact]
    public void Validate_NullNestedProperty_IsSkipped()
    {
        var validator = new DataAnnotationsConfigValidator<DatabaseOptions>();
        var candidate = new DatabaseOptions { Pool = null! };

        ConfigValidationResult result = validator.Validate(candidate, null);

        Assert.Same(ConfigValidationResult.Success, result);
    }

    [Fact]
    public void Validate_NullCandidate_ThrowsArgumentNullException()
    {
        var validator = new DataAnnotationsConfigValidator<DatabaseOptions>();

        Assert.Throws<ArgumentNullException>(() => validator.Validate(null!, null));
    }

    [Fact]
    public void Constructor_NegativeMaxDepth_ThrowsArgumentOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new DataAnnotationsConfigValidator<DatabaseOptions>(maxDepth: -1));
    }

    [Fact]
    public void Validate_IgnoresCurrentArgument()
    {
        var validator = new DataAnnotationsConfigValidator<DatabaseOptions>();
        var invalid = new DatabaseOptions { ConnectionString = null };

        ConfigValidationResult withoutCurrent = validator.Validate(invalid, null);
        ConfigValidationResult withInvalidCurrent = validator.Validate(invalid, invalid);

        Assert.Equal(withoutCurrent.Errors, withInvalidCurrent.Errors);
        Assert.Equal(withoutCurrent.IsValid, withInvalidCurrent.IsValid);
    }
}
