namespace ConfigHotReload;

/// <summary>
/// An immutable, versioned view of bound options. Each successful reload produces a new snapshot
/// via <see cref="Next"/>, which is then swapped in atomically.
/// </summary>
/// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
/// <param name="Value">The bound options instance.</param>
/// <param name="Version">Monotonically increasing version number, starting at 1.</param>
/// <param name="Timestamp">UTC time the snapshot was created.</param>
public sealed record ConfigSnapshot<TOptions>(TOptions Value, long Version, DateTimeOffset Timestamp) where TOptions : class
{
    /// <inheritdoc cref="ConfigSnapshot{TOptions}(TOptions, long, DateTimeOffset)"/>
    public TOptions Value { get; init; } = Value ?? throw new ArgumentNullException(nameof(Value));

    /// <inheritdoc cref="ConfigSnapshot{TOptions}(TOptions, long, DateTimeOffset)"/>
    public long Version { get; init; } = Version >= 1
        ? Version
        : throw new ArgumentOutOfRangeException(nameof(Version), Version, "Version must be at least 1.");

    /// <inheritdoc cref="ConfigSnapshot{TOptions}(TOptions, long, DateTimeOffset)"/>
    public DateTimeOffset Timestamp { get; init; } = Timestamp;

    /// <summary>Creates the first snapshot, with version 1.</summary>
    /// <param name="value">The bound options instance.</param>
    /// <param name="now">The creation time.</param>
    /// <returns>A snapshot with <see cref="Version"/> set to 1.</returns>
    public static ConfigSnapshot<TOptions> Initial(TOptions value, DateTimeOffset now) => new(value, 1, now);

    /// <summary>Creates the successor snapshot, with version incremented by one.</summary>
    /// <param name="value">The newly bound options instance.</param>
    /// <param name="now">The creation time of the successor.</param>
    /// <returns>A new snapshot whose <see cref="Version"/> is this snapshot's version plus one.</returns>
    public ConfigSnapshot<TOptions> Next(TOptions value, DateTimeOffset now) => new(value, Version + 1, now);
}
