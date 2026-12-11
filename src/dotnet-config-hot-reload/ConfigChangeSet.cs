namespace ConfigHotReload;

/// <summary>
/// Describes a single reload: the previous and new snapshots plus a property-level diff.
/// </summary>
/// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
/// <param name="Previous">The snapshot that was active before the reload.</param>
/// <param name="Current">The snapshot that is active after the reload.</param>
/// <param name="Version">The version number assigned to <paramref name="Current"/>.</param>
/// <param name="Changes">Property-level differences between the two snapshots.</param>
/// <param name="Timestamp">UTC time the swap was committed.</param>
public sealed record ConfigChangeSet<TOptions>(
    TOptions Previous,
    TOptions Current,
    long Version,
    IReadOnlyList<ConfigPropertyChange> Changes,
    DateTimeOffset Timestamp) where TOptions : class
{
    /// <inheritdoc cref="ConfigChangeSet{TOptions}(TOptions, TOptions, long, IReadOnlyList{ConfigPropertyChange}, DateTimeOffset)"/>
    public TOptions Previous { get; init; } = Previous ?? throw new ArgumentNullException(nameof(Previous));

    /// <inheritdoc cref="ConfigChangeSet{TOptions}(TOptions, TOptions, long, IReadOnlyList{ConfigPropertyChange}, DateTimeOffset)"/>
    public TOptions Current { get; init; } = Current ?? throw new ArgumentNullException(nameof(Current));

    /// <inheritdoc cref="ConfigChangeSet{TOptions}(TOptions, TOptions, long, IReadOnlyList{ConfigPropertyChange}, DateTimeOffset)"/>
    public long Version { get; init; } = Version >= 1
        ? Version
        : throw new ArgumentOutOfRangeException(nameof(Version), Version, "Version must be at least 1.");

    /// <inheritdoc cref="ConfigChangeSet{TOptions}(TOptions, TOptions, long, IReadOnlyList{ConfigPropertyChange}, DateTimeOffset)"/>
    public IReadOnlyList<ConfigPropertyChange> Changes { get; init; } = Changes ?? throw new ArgumentNullException(nameof(Changes));
}

/// <summary>
/// A single changed property, addressed by its dotted path (e.g. <c>Database.Pool.MaxSize</c>).
/// </summary>
/// <param name="Path">Dotted property path relative to the options root.</param>
/// <param name="OldValue">The previous value, or <c>null</c>.</param>
/// <param name="NewValue">The new value, or <c>null</c>.</param>
public sealed record ConfigPropertyChange(string Path, object? OldValue, object? NewValue)
{
    /// <inheritdoc cref="ConfigPropertyChange(string, object?, object?)"/>
    public string Path { get; init; } = string.IsNullOrWhiteSpace(Path)
        ? throw new ArgumentException("Path cannot be null, empty or whitespace.", nameof(Path))
        : Path;
}

/// <summary>
/// Outcome of validating a candidate options instance.
/// </summary>
/// <remarks>
/// Invariants: a valid result has no errors; an invalid result has at least one error; no error message is null or whitespace.
/// Construction throws <see cref="ArgumentException"/> (or <see cref="ArgumentNullException"/> for null <c>Errors</c>) when they are violated.
/// </remarks>
/// <param name="IsValid">Whether the candidate may be promoted.</param>
/// <param name="Errors">Human-readable failure messages; empty when valid, non-empty when invalid.</param>
public sealed record ConfigValidationResult(bool IsValid, IReadOnlyList<string> Errors)
{
    /// <summary>A shared successful result.</summary>
    public static readonly ConfigValidationResult Success = new(true, Array.Empty<string>());

    /// <inheritdoc cref="ConfigValidationResult(bool, IReadOnlyList{string})"/>
    public IReadOnlyList<string> Errors { get; init; } = RequireConsistent(Errors, IsValid);

    /// <summary>Creates a failed result from one or more error messages.</summary>
    /// <param name="errors">Failure messages.</param>
    /// <returns>A failed result.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="errors"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="errors"/> is empty or contains a null/whitespace message.</exception>
    public static ConfigValidationResult Fail(params string[] errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (errors.Length == 0)
        {
            throw new ArgumentException("At least one error message is required.", nameof(errors));
        }

        for (int i = 0; i < errors.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(errors[i]))
            {
                throw new ArgumentException($"Error message at index {i} is null or whitespace.", nameof(errors));
            }
        }

        return new(false, (string[])errors.Clone());
    }

    private static IReadOnlyList<string> RequireConsistent(IReadOnlyList<string> errors, bool isValid)
    {
        if (errors is null)
        {
            throw new ArgumentNullException(nameof(Errors));
        }

        if (isValid && errors.Count > 0)
        {
            throw new ArgumentException("A valid result cannot carry errors.", nameof(Errors));
        }

        if (!isValid && errors.Count == 0)
        {
            throw new ArgumentException("An invalid result requires at least one error.", nameof(Errors));
        }

        for (int i = 0; i < errors.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(errors[i]))
            {
                throw new ArgumentException($"Error message at index {i} is null or whitespace.", nameof(Errors));
            }
        }

        return errors;
    }
}
