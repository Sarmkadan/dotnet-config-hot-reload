using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace ConfigHotReload;

/// <summary>
/// An <see cref="IConfigValidator{TOptions}"/> that applies <see cref="System.ComponentModel.DataAnnotations"/>
/// attributes to a candidate options instance. Each failed <see cref="ValidationResult"/> becomes one error message
/// formatted as <c>"{MemberNames}: {ErrorMessage}"</c>, or just <c>ErrorMessage</c> when no member names are reported.
/// </summary>
/// <remarks>
/// When recursion is enabled, public readable class-typed properties (excluding <see cref="string"/> and types in the
/// <c>System</c> namespace) are validated as well. Their member names are prefixed with the dotted path of the parent
/// property, for example <c>Pool.MaxSize</c>. Model elements of collections are validated too: list and array elements
/// are addressed by index (<c>Endpoints[1].Port</c>) and dictionary values by key (<c>Tenants[acme].Name</c>). Null
/// elements and scalar or string elements are skipped. Each object instance is validated at most once per call, so
/// reference cycles and shared instances do not loop or report duplicates.
/// </remarks>
/// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
public sealed class DataAnnotationsConfigValidator<TOptions> : IConfigValidator<TOptions> where TOptions : class
{
    private const string FallbackMessage = "Validation failed";

    private readonly bool _recurse;
    private readonly int _maxDepth;

    /// <summary>
    /// Creates a validator that applies data annotations to the candidate and, optionally, to its nested objects.
    /// </summary>
    /// <param name="recurse">
    /// <c>true</c> to also validate nested class-typed public properties; <c>false</c> to validate only the root object.
    /// </param>
    /// <param name="maxDepth">
    /// Maximum nesting level to validate below the root. <c>0</c> validates only the root object, <c>1</c> also validates
    /// its direct nested objects, and so on. Ignored when <paramref name="recurse"/> is <c>false</c>.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxDepth"/> is negative.</exception>
    public DataAnnotationsConfigValidator(bool recurse = true, int maxDepth = 8)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxDepth);

        _recurse = recurse;
        _maxDepth = maxDepth;
    }

    /// <summary>
    /// Validates <paramref name="candidate"/> against its data annotations. The <paramref name="current"/> instance is not considered.
    /// </summary>
    /// <param name="candidate">The newly bound options instance.</param>
    /// <param name="current">The currently active instance, or <c>null</c> on first load. Not used by this validator.</param>
    /// <returns>
    /// <see cref="ConfigValidationResult.Success"/> when no annotation fails; otherwise a failed result listing every failure.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="candidate"/> is null.</exception>
    public ConfigValidationResult Validate(TOptions candidate, TOptions? current)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        List<string> errors = [];
        HashSet<object> visited = new(ReferenceEqualityComparer.Instance);

        ValidateInstance(candidate, path: null, depth: 0, visited, errors);

        return errors.Count == 0
            ? ConfigValidationResult.Success
            : ConfigValidationResult.Fail(errors.ToArray());
    }

    private void ValidateInstance(object instance, string? path, int depth, HashSet<object> visited, List<string> errors)
    {
        if (!visited.Add(instance))
        {
            return;
        }

        List<ValidationResult> results = [];
        Validator.TryValidateObject(instance, new ValidationContext(instance), results, validateAllProperties: true);

        foreach (ValidationResult result in results)
        {
            errors.Add(FormatError(result, path));
        }

        if (!_recurse || depth >= _maxDepth)
        {
            return;
        }

        foreach (PropertyInfo property in instance.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            bool isNested = IsNestedObjectProperty(property);

            if (!isNested && !IsCollectionProperty(property))
            {
                continue;
            }

            object? value = property.GetValue(instance);

            if (value is null)
            {
                continue;
            }

            string childPath = path is null ? property.Name : $"{path}.{property.Name}";

            if (isNested)
            {
                ValidateInstance(value, childPath, depth + 1, visited, errors);
            }
            else
            {
                ValidateCollectionElements(value, childPath, depth + 1, visited, errors);
            }
        }
    }

    private void ValidateCollectionElements(object collection, string path, int depth, HashSet<object> visited, List<string> errors)
    {
        if (collection is IDictionary dictionary)
        {
            foreach (DictionaryEntry entry in dictionary)
            {
                if (entry.Value is not null && IsModelType(entry.Value.GetType()))
                {
                    ValidateInstance(entry.Value, $"{path}[{entry.Key}]", depth, visited, errors);
                }
            }

            return;
        }

        if (collection is not string and IEnumerable enumerable)
        {
            int index = 0;

            foreach (object? element in enumerable)
            {
                if (element is not null && IsModelType(element.GetType()))
                {
                    ValidateInstance(element, $"{path}[{index}]", depth, visited, errors);
                }

                index++;
            }
        }
    }

    private static bool IsNestedObjectProperty(PropertyInfo property)
    {
        if (!property.CanRead || property.GetIndexParameters().Length > 0)
        {
            return false;
        }

        return IsModelType(property.PropertyType);
    }

    private static bool IsCollectionProperty(PropertyInfo property)
    {
        return property.CanRead
            && property.GetIndexParameters().Length == 0
            && property.PropertyType != typeof(string)
            && typeof(IEnumerable).IsAssignableFrom(property.PropertyType);
    }

    private static bool IsModelType(Type type)
    {
        // Arrays are classes whose namespace is their element's, so they are excluded explicitly; their elements are
        // validated through the collection path instead.
        if (!type.IsClass || type.IsArray || type == typeof(string))
        {
            return false;
        }

        // Framework types (collections, Uri, CultureInfo, ...) are not configuration models; skip them.
        string? ns = type.Namespace;

        return ns is null || (ns != "System" && !ns.StartsWith("System.", StringComparison.Ordinal));
    }

    private static string FormatError(ValidationResult result, string? path)
    {
        string message = string.IsNullOrWhiteSpace(result.ErrorMessage)
            ? FallbackMessage
            : result.ErrorMessage;

        IEnumerable<string> members = result.MemberNames.Where(member => !string.IsNullOrWhiteSpace(member));

        if (path is not null)
        {
            // A nested failure without member names is attributed to the nested property itself.
            members = members.Any()
                ? members.Select(member => $"{path}.{member}")
                : [path];
        }

        string prefix = string.Join(",", members);

        return prefix.Length == 0
            ? message
            : $"{prefix}: {message}";
    }
}
