namespace ConfigHotReload;

/// <summary>
/// An <see cref="IConfigValidator{TOptions}"/> that runs several validators against the same candidate and combines their outcomes.
/// Every inner validator runs, even after a failure, so the caller receives the complete list of problems.
/// The composite succeeds only when every inner validator succeeds. Duplicate error messages are reported once,
/// in the order they were first seen.
/// </summary>
/// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
public sealed class CompositeConfigValidator<TOptions> : IConfigValidator<TOptions> where TOptions : class
{
    private readonly List<IConfigValidator<TOptions>> _validators;

    /// <summary>
    /// Creates a composite from a sequence of validators. Validators run in the sequence order.
    /// </summary>
    /// <param name="validators">The validators to combine. An empty sequence yields a composite that always succeeds.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="validators"/> is null or contains a null element.</exception>
    public CompositeConfigValidator(IEnumerable<IConfigValidator<TOptions>> validators)
    {
        ArgumentNullException.ThrowIfNull(validators);

        _validators = validators.ToList();

        foreach (IConfigValidator<TOptions>? validator in _validators)
        {
            ArgumentNullException.ThrowIfNull(validator, nameof(validators));
        }
    }

    /// <summary>
    /// Creates a composite from a list of validators. Validators run in the argument order.
    /// </summary>
    /// <param name="validators">The validators to combine. An empty list yields a composite that always succeeds.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="validators"/> is null or contains a null element.</exception>
    public CompositeConfigValidator(params IConfigValidator<TOptions>[] validators)
        : this((IEnumerable<IConfigValidator<TOptions>>)validators)
    {
    }

    /// <summary>
    /// Gets the inner validators in execution order.
    /// </summary>
    public IReadOnlyList<IConfigValidator<TOptions>> Validators => _validators;

    /// <summary>
    /// Runs every inner validator and merges their failures.
    /// </summary>
    /// <param name="candidate">The newly bound options instance.</param>
    /// <param name="current">The currently active instance, or <c>null</c> on first load.</param>
    /// <returns>
    /// <see cref="ConfigValidationResult.Success"/> when every inner result is valid; otherwise a failed result
    /// holding the de-duplicated errors of all failing inner results.
    /// </returns>
    public ConfigValidationResult Validate(TOptions candidate, TOptions? current)
    {
        List<string> errors = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        bool allValid = true;

        foreach (IConfigValidator<TOptions> validator in _validators)
        {
            ConfigValidationResult result = validator.Validate(candidate, current);

            if (result.IsValid)
            {
                continue;
            }

            allValid = false;

            foreach (string error in result.Errors)
            {
                if (seen.Add(error))
                {
                    errors.Add(error);
                }
            }
        }

        return allValid
            ? ConfigValidationResult.Success
            : new ConfigValidationResult(false, errors);
    }
}
