namespace ConfigHotReload;

/// <summary>
/// Validates a freshly bound <typeparamref name="TOptions"/> instance before it is promoted
/// to the current snapshot. A failed validation keeps the previous snapshot live (zero-downtime).
/// </summary>
/// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
public interface IConfigValidator<TOptions> where TOptions : class
{
    /// <summary>
    /// Validates <paramref name="candidate"/> against the currently active <paramref name="current"/> value.
    /// </summary>
    /// <param name="candidate">The newly bound options instance.</param>
    /// <param name="current">The currently active instance, or <c>null</c> on first load.</param>
    /// <returns>A result describing success or the list of failures.</returns>
    ConfigValidationResult Validate(TOptions candidate, TOptions? current);
}
