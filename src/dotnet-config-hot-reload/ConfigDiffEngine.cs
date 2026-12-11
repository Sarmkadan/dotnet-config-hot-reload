using System.Collections;
using System.Globalization;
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
    /// The maximum number of dotted path segments at which an object is still expanded. A nested object whose path already has
    /// <paramref name="maxDepth"/> segments is compared as a leaf value using <see cref="object.Equals(object?)"/>, falling back to
    /// <see cref="object.ToString"/> when the type overrides it. With <c>1</c>, only top-level properties are reported and
    /// <c>Pool</c> is a single leaf. Collection indices do not add a level.
    /// </param>
    /// <returns>
    /// The changed properties ordered by <see cref="ConfigPropertyChange.Path"/> (ordinal, with collection indexes in numeric order),
    /// or an empty list when nothing changed.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxDepth"/> is less than 1.</exception>
    public static IReadOnlyList<ConfigPropertyChange> Diff<TOptions>(TOptions? previous, TOptions? current, int maxDepth) where TOptions : class
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDepth, 1);

        var changes = new List<ConfigPropertyChange>();
        CompareObjects(string.Empty, previous, current, typeof(TOptions), pathDepth: 0, maxDepth, changes);
        changes.Sort(static (a, b) => ComparePaths(a.Path, b.Path));
        return changes;
    }

    // pathDepth is the number of dotted segments in prefix; the properties of this object sit one segment deeper.
    private static void CompareObjects(string prefix, object? previous, object? current, Type type, int pathDepth, int maxDepth, List<ConfigPropertyChange> changes)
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
                pathDepth + 1,
                maxDepth,
                changes);
        }
    }

    // pathDepth is the number of dotted segments in path. Collections never become leaves; their elements share the collection's depth.
    private static void CompareValues(string path, object? previous, object? current, int pathDepth, int maxDepth, List<ConfigPropertyChange> changes)
    {
        if (previous is null && current is null)
        {
            return;
        }

        Type type = (previous ?? current)!.GetType();
        bool mismatch = (previous is not null && previous.GetType() != type) || (current is not null && current.GetType() != type);

        if (mismatch || IsLeaf(type) || (!IsCollection(type) && pathDepth >= maxDepth))
        {
            AddLeafChange(path, previous, current, changes);
            return;
        }

        if (previous is IDictionary || current is IDictionary)
        {
            CompareDictionaries(path, previous as IDictionary, current as IDictionary, pathDepth, maxDepth, changes);
            return;
        }

        if (IsCollection(type))
        {
            CompareSequences(path, previous as IEnumerable, current as IEnumerable, pathDepth, maxDepth, changes);
            return;
        }

        CompareObjects(path, previous, current, type, pathDepth, maxDepth, changes);
    }

    private static void CompareSequences(string path, IEnumerable? previous, IEnumerable? current, int pathDepth, int maxDepth, List<ConfigPropertyChange> changes)
    {
        List<object?> left = Materialize(previous);
        List<object?> right = Materialize(current);
        int common = Math.Min(left.Count, right.Count);

        for (int i = 0; i < common; i++)
        {
            CompareValues($"{path}[{i}]", left[i], right[i], pathDepth, maxDepth, changes);
        }

        // Elements beyond the shorter sequence are compared against null, so complex elements are reported per property.
        // A null element has no properties to compare, so it is reported explicitly to keep the length change visible.
        for (int i = common; i < left.Count; i++)
        {
            if (left[i] is null)
            {
                changes.Add(new ConfigPropertyChange($"{path}[{i}]", null, null));
            }
            else
            {
                CompareValues($"{path}[{i}]", left[i], null, pathDepth, maxDepth, changes);
            }
        }

        for (int i = common; i < right.Count; i++)
        {
            if (right[i] is null)
            {
                changes.Add(new ConfigPropertyChange($"{path}[{i}]", null, null));
            }
            else
            {
                CompareValues($"{path}[{i}]", null, right[i], pathDepth, maxDepth, changes);
            }
        }
    }

    // Entries are matched by key, so inserting one key leaves the others' paths unchanged. A key missing on one side reads as null.
    private static void CompareDictionaries(string path, IDictionary? previous, IDictionary? current, int pathDepth, int maxDepth, List<ConfigPropertyChange> changes)
    {
        Dictionary<string, object?> left = KeyByName(previous);
        Dictionary<string, object?> right = KeyByName(current);

        foreach (string name in left.Keys.Union(right.Keys, StringComparer.Ordinal))
        {
            left.TryGetValue(name, out object? oldValue);
            right.TryGetValue(name, out object? newValue);
            CompareValues($"{path}[{name}]", oldValue, newValue, pathDepth, maxDepth, changes);
        }
    }

    private static Dictionary<string, object?> KeyByName(IDictionary? source)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (source is null)
        {
            return result;
        }

        foreach (DictionaryEntry entry in source)
        {
            result[Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? string.Empty] = entry.Value;
        }

        return result;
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
    // Non-collection framework classes in the System namespaces (Uri, Version, IPAddress, CultureInfo, Type) are leaves too: their
    // public members are framework internals, and some getters throw for valid values (a relative Uri's Host). They compare by Equals
    // or ToString, so a changed Uri is one change at its own path.
    private static bool IsLeaf(Type type) =>
        type.IsValueType
        || type == typeof(string)
        || (!IsCollection(type) && type.Namespace is { } ns && (ns == "System" || ns.StartsWith("System.", StringComparison.Ordinal)));

    private static bool IsCollection(Type type) => type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type);

    private static bool OverridesToString(Type type) =>
        type.GetMethod(nameof(ToString), Type.EmptyTypes)?.DeclaringType != typeof(object);

    // Compares paths ordinally, except that a run of digits right after '[' is compared by value, so Hosts[2] sorts before Hosts[10].
    private static int ComparePaths(string a, string b)
    {
        int i = 0;
        int j = 0;

        while (i < a.Length && j < b.Length)
        {
            if (IsIndexStart(a, i) && IsIndexStart(b, j))
            {
                int endA = DigitRunEnd(a, i);
                int endB = DigitRunEnd(b, j);
                int order = CompareDigitRuns(a.AsSpan(i, endA - i), b.AsSpan(j, endB - j));
                if (order != 0)
                {
                    return order;
                }

                i = endA;
                j = endB;
                continue;
            }

            if (a[i] != b[j])
            {
                return a[i].CompareTo(b[j]);
            }

            i++;
            j++;
        }

        if (i < a.Length)
        {
            return 1;
        }

        if (j < b.Length)
        {
            return -1;
        }

        // Equal numerically (for example Hosts[02] and Hosts[2]); the ordinal comparison keeps the order total.
        return string.CompareOrdinal(a, b);
    }

    private static bool IsIndexStart(string path, int position) =>
        position > 0 && path[position - 1] == '[' && char.IsAsciiDigit(path[position]);

    private static int DigitRunEnd(string path, int start)
    {
        int end = start;
        while (end < path.Length && char.IsAsciiDigit(path[end]))
        {
            end++;
        }

        return end;
    }

    // Compares two digit runs by value without parsing, so arbitrarily long indexes cannot overflow.
    private static int CompareDigitRuns(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
    {
        left = left.TrimStart('0');
        right = right.TrimStart('0');

        if (left.Length != right.Length)
        {
            return left.Length.CompareTo(right.Length);
        }

        return left.SequenceCompareTo(right);
    }

    private static string Join(string prefix, string name) => prefix.Length == 0 ? name : $"{prefix}.{name}";
}
