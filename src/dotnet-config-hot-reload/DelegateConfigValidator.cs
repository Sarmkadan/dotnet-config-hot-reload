namespace ConfigHotReload;

/// <summary>
/// An <see cref="IConfigValidator{TOptions}"/> that delegates validation to a caller-supplied function.
/// Use the constructors to supply either a full validation function or a function that only collects error messages.
/// </summary>
/// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
public sealed class DelegateConfigValidator<TOptions> : IConfigValidator<TOptions> where TOptions : class
{
    private readonly Func<TOptions, TOptions?, ConfigValidationResult> _validate;

    /// <summary>
    /// Creates a validator from a function that receives both the candidate and the currently active value.
    /// </summary>
    /// <param name="validate">
    /// Validation function. Receives the candidate and the current instance (<c>null</c> on first load),
    /// and returns the outcome. Must not return <c>null</c>; use <see cref="ConfigValidationResult.Success"/> for a valid candidate.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="validate"/> is null.</exception>
    public DelegateConfigValidator(Func<TOptions, TOptions?, ConfigValidationResult> validate)
    {
        ArgumentNullException.ThrowIfNull(validate);

        _validate = validate;
    }

    /// <summary>
    /// Creates a validator from a function that returns error messages for the candidate.
    /// An empty sequence means the candidate is valid.
    /// </summary>
    /// <param name="collectErrors">
    /// Function returning zero or more error messages for the candidate. The current instance is not considered.
    /// A <c>null</c> sequence is treated as no errors; <c>null</c>, empty and whitespace entries are ignored.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="collectErrors"/> is null.</exception>
    public DelegateConfigValidator(Func<TOptions, IEnumerable<string>> collectErrors)
    {
        ArgumentNullException.ThrowIfNull(collectErrors);

        _validate = (candidate, _) =>
        {
            IEnumerable<string>? messages = collectErrors(candidate);
            string[] errors = messages is null
                ? Array.Empty<string>()
                : messages.Where(message => !string.IsNullOrWhiteSpace(message)).ToArray();

            return errors.Length == 0
                ? ConfigValidationResult.Success
                : ConfigValidationResult.Fail(errors);
        };
    }

    /// <summary>
    /// Builds a validator that fails with <paramref name="errorMessage"/> whenever <paramref name="predicate"/> returns false.
    /// </summary>
    /// <param name="predicate">Condition the candidate must satisfy.</param>
    /// <param name="errorMessage">Failure message reported when the predicate is false.</param>
    /// <returns>A validator enforcing the requirement.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="predicate"/> or <paramref name="errorMessage"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="errorMessage"/> is empty or whitespace.</exception>
    public static DelegateConfigValidator<TOptions> Require(Func<TOptions, bool> predicate, string errorMessage)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);

        return new DelegateConfigValidator<TOptions>((candidate, _) =>
            predicate(candidate)
                ? ConfigValidationResult.Success
                : ConfigValidationResult.Fail(errorMessage));
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="candidate"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the validation delegate returns <c>null</c>.</exception>
    public ConfigValidationResult Validate(TOptions candidate, TOptions? current)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        ConfigValidationResult? result = _validate(candidate, current);

        return result ?? throw new InvalidOperationException(
            "The validation delegate returned null; return ConfigValidationResult.Success instead.");
    }
}
