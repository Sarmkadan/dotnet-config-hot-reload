using System.Collections;
using System.Reflection;

namespace ConfigHotReload;

/// <summary>
/// Computes property-level differences between two options instances, producing the
/// <see cref="ConfigPropertyChange"/> list carried by <see cref="ConfigChangeSet{TOptions}"/>.
/// </summary>
public static class ConfigDiffEngine
{
    /// <summary>
    /// Compares two options instances property by property.
    /// </summary>
    /// <typeparam name="TOptions">The options class. Its public readable instance properties are compared.</typeparam>
    /// <param name="previous">The previous options instance, or <c>null</c>.</param>
    /// <param name="current">The current options instance, or <c>null</c>.</param>
    /// <param name="maxDepth">
    /// How many levels of nested objects to descend into. Each nested object (including a collection element that is an object)
    /// counts as one level. Objects beyond this depth are compared as leaf values using <see cref="object.Equals(object?)"/>,
    /// falling back to <see cref="object.ToString"/> when the type overrides it.
    /// </param>
    /// <returns>
    /// The changed properties ordered by <see cref="ConfigPropertyChange.Path"/> (ordinal), or an empty list when nothing changed.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxDepth"/> is negative.</exception>
    public static IReadOnlyList<ConfigPropertyChange> Diff<TOptions>(TOptions? previous, TOptions? current, int maxDepth) where TOptions : class
    {
        if (maxDepth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDepth), maxDepth, "Max depth cannot be negative.");
        }

        var changes = new List<ConfigPropertyChange>();
        CompareObjects(string.Empty, previous, current, typeof(TOptions), depth: 0, maxDepth, changes);
        changes.Sort(static (a, b) => string.CompareOrdinal(a.Path, b.Path));
        return changes;
    }

    private static void CompareObjects(string prefix, object? previous, object? current, Type type, int depth, int maxDepth, List<ConfigPropertyChange> changes)
    {
        // A missing side reads every property as null, so a null-to-object transition reports each property.
        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            CompareValues(
                Join(prefix, property.Name),
                previous is null ? null : property.GetValue(previous),
                current is null ? null : property.GetValue(current),
                depth,
                maxDepth,
                changes);
        }
    }

    private static void CompareValues(string path, object? previous, object? current, int depth, int maxDepth, List<ConfigPropertyChange> changes)
    {
        if (previous is null && current is null)
        {
            return;
        }

        Type type = (previous ?? current)!.GetType();
        bool mismatch = (previous is not null && previous.GetType() != type) || (current is not null && current.GetType() != type);

        if (mismatch || IsLeaf(type) || (!IsCollection(type) && depth >= maxDepth))
        {
            AddLeafChange(path, previous, current, changes);
            return;
        }

        if (IsCollection(type))
        {
            CompareSequences(path, previous as IEnumerable, current as IEnumerable, depth, maxDepth, changes);
            return;
        }

        CompareObjects(path, previous, current, type, depth + 1, maxDepth, changes);
    }

    private static void CompareSequences(string path, IEnumerable? previous, IEnumerable? current, int depth, int maxDepth, List<ConfigPropertyChange> changes)
    {
        List<object?> left = Materialize(previous);
        List<object?> right = Materialize(current);
        int common = Math.Min(left.Count, right.Count);

        for (int i = 0; i < common; i++)
        {
            CompareValues($"{path}[{i}]", left[i], right[i], depth, maxDepth, changes);
        }

        // Elements beyond the shorter sequence are reported whole, with null on the missing side.
        for (int i = common; i < left.Count; i++)
        {
            changes.Add(new ConfigPropertyChange($"{path}[{i}]", left[i], null));
        }

        for (int i = common; i < right.Count; i++)
        {
            changes.Add(new ConfigPropertyChange($"{path}[{i}]", null, right[i]));
        }
    }

    private static List<object?> Materialize(IEnumerable? source) =>
        source is null ? new List<object?>() : source.Cast<object?>().ToList();

    private static void AddLeafChange(string path, object? previous, object? current, List<ConfigPropertyChange> changes)
    {
        if (!LeafEquals(previous, current))
        {
            changes.Add(new ConfigPropertyChange(path, previous, current));
        }
    }

    private static bool LeafEquals(object? previous, object? current)
    {
        if (ReferenceEquals(previous, current))
        {
            return true;
        }

        if (previous is null || current is null)
        {
            return false;
        }

        if (previous.Equals(current))
        {
            return true;
        }

        // Reference-equality types (no value Equals) can still compare equal by a meaningful ToString.
        Type type = previous.GetType();
        return type == current.GetType()
            && OverridesToString(type)
            && string.Equals(previous.ToString(), current.ToString(), StringComparison.Ordinal);
    }

    // Primitives, enums, decimal, DateTime(Offset), TimeSpan, Guid, Nullable<T> (boxed as its underlying type) and other structs.
    private static bool IsLeaf(Type type) => type.IsValueType || type == typeof(string);

    private static bool IsCollection(Type type) => type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type);

    private static bool OverridesToString(Type type) =>
        type.GetMethod(nameof(ToString), Type.EmptyTypes)?.DeclaringType != typeof(object);

    private static string Join(string prefix, string name) => prefix.Length == 0 ? name : $"{prefix}.{name}";
}
