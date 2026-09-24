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
    DateTimeOffset Timestamp) where TOptions : class;

/// <summary>
/// A single changed property, addressed by its dotted path (e.g. <c>Database.Pool.MaxSize</c>).
/// </summary>
/// <param name="Path">Dotted property path relative to the options root.</param>
/// <param name="OldValue">The previous value, or <c>null</c>.</param>
/// <param name="NewValue">The new value, or <c>null</c>.</param>
public sealed record ConfigPropertyChange(string Path, object? OldValue, object? NewValue);

/// <summary>
/// Outcome of validating a candidate options instance.
/// </summary>
/// <param name="IsValid">Whether the candidate may be promoted.</param>
/// <param name="Errors">Human-readable failure messages; empty when valid.</param>
public sealed record ConfigValidationResult(bool IsValid, IReadOnlyList<string> Errors)
{
    /// <summary>A shared successful result.</summary>
    public static readonly ConfigValidationResult Success = new(true, Array.Empty<string>());

    /// <summary>Creates a failed result from one or more error messages.</summary>
    /// <param name="errors">Failure messages.</param>
    /// <returns>A failed result.</returns>
    public static ConfigValidationResult Fail(params string[] errors) => new(false, errors);
}
