namespace ConfigHotReload;

/// <summary>
/// Replaces the old and new values of sensitive property changes with <see cref="Mask"/>
/// so that secrets such as connection strings never leave the reload pipeline in clear text.
/// </summary>
public static class SensitiveValueMasker
{
    /// <summary>The placeholder written in place of a sensitive value.</summary>
    public const string Mask = "***";

    /// <summary>
    /// Masks the values of every change whose path matches one of <paramref name="sensitivePaths"/>.
    /// </summary>
    /// <remarks>
    /// Matching is case-insensitive. An entry matches its own path, and any path nested beneath it
    /// (a following <c>.</c> or <c>[</c>), so <c>Database</c> covers <c>Database.ConnectionString</c>
    /// and <c>Database.Hosts[0]</c>. An entry ending in <c>.*</c> matches only the descendants of the
    /// prefix before it, so <c>Database.*</c> covers <c>Database.ConnectionString</c> but not <c>Database</c>.
    /// Null values stay null, so a masked change still reports whether a value was added or removed.
    /// </remarks>
    /// <param name="changes">The property-level changes to inspect.</param>
    /// <param name="sensitivePaths">Dotted paths, or <c>.*</c> wildcard prefixes, whose values must be hidden.</param>
    /// <returns>
    /// The same <paramref name="changes"/> instance when no value needs masking; otherwise a new list
    /// in the original order, with the matching changes replaced by masked copies.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="changes"/> or <paramref name="sensitivePaths"/> is null.</exception>
    public static IReadOnlyList<ConfigPropertyChange> Apply(
        IReadOnlyList<ConfigPropertyChange> changes,
        IReadOnlySet<string> sensitivePaths)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(sensitivePaths);

        if (changes.Count == 0 || sensitivePaths.Count == 0)
        {
            return changes;
        }

        List<ConfigPropertyChange>? masked = null;

        for (int i = 0; i < changes.Count; i++)
        {
            ConfigPropertyChange change = changes[i];

            bool sensitive = IsMaskedPath(change.Path, sensitivePaths)
                || CoversSensitivePath(change.Path, change.OldValue, change.NewValue, sensitivePaths);

            if (!sensitive || (change.OldValue is null && change.NewValue is null))
            {
                masked?.Add(change);
                continue;
            }

            masked ??= CopyPrefix(changes, i);
            masked.Add(change with
            {
                OldValue = change.OldValue is null ? null : Mask,
                NewValue = change.NewValue is null ? null : Mask,
            });
        }

        return masked is null ? changes : masked;
    }

    /// <summary>
    /// Copies the first <paramref name="count"/> changes into a new list, so masking can start mid-way.
    /// </summary>
    private static List<ConfigPropertyChange> CopyPrefix(IReadOnlyList<ConfigPropertyChange> changes, int count)
    {
        var result = new List<ConfigPropertyChange>(changes.Count);

        for (int i = 0; i < count; i++)
        {
            result.Add(changes[i]);
        }

        return result;
    }

    /// <summary>
    /// Determines whether a change reports a whole object (or collection) that contains a sensitive entry,
    /// such as <c>Credentials</c> for <c>Credentials.Password</c>, so that the object must be masked as a whole.
    /// </summary>
    /// <remarks>
    /// Only non-scalar values count: a <c>string</c> or value type cannot contain a sensitive child, so
    /// scalar changes such as <c>Tokens</c> "a" to "b" stay visible under the wildcard <c>Tokens.*</c>.
    /// </remarks>
    private static bool CoversSensitivePath(string path, object? oldValue, object? newValue, IReadOnlySet<string> sensitivePaths)
    {
        if (!IsComplex(oldValue) && !IsComplex(newValue))
        {
            return false;
        }

        foreach (string entry in sensitivePaths)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                continue;
            }

            bool isWildcard = entry.EndsWith(".*", StringComparison.Ordinal);
            string prefix = isWildcard ? entry[..^2] : entry;

            if (isWildcard && prefix.Equals(path, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (prefix.StartsWith(path + ".", StringComparison.OrdinalIgnoreCase)
                || prefix.StartsWith(path + "[", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="value"/> is non-null and is neither a <c>string</c> nor a value type.
    /// </summary>
    private static bool IsComplex(object? value) =>
        value is not null && value is not string && !value.GetType().IsValueType;

    /// <summary>
    /// Determines whether <paramref name="path"/> is covered by any entry in <paramref name="sensitivePaths"/>.
    /// </summary>
    private static bool IsMaskedPath(string path, IReadOnlySet<string> sensitivePaths)
    {
        foreach (string entry in sensitivePaths)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                continue;
            }

            if (entry == "*" || IsDescendantOf(path, entry))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="path"/> equals <paramref name="entry"/> or is nested beneath it.
    /// Both are compared segment by segment; see <see cref="SegmentMatches"/> for the rules on names and indexes.
    /// </summary>
    /// <remarks>
    /// A trailing <c>*</c> segment needs a further path segment, or an index on the parent segment,
    /// so <c>Tokens.*</c> matches <c>Tokens[0]</c> and <c>Tokens.Primary</c> but not <c>Tokens</c>.
    /// </remarks>
    private static bool IsDescendantOf(string path, string entry)
    {
        List<PathSegment> pathSegments = ParseSegments(path);
        List<PathSegment> entrySegments = ParseSegments(entry);

        for (int i = 0; i < entrySegments.Count; i++)
        {
            if (i == pathSegments.Count)
            {
                bool isTrailingWildcard = i == entrySegments.Count - 1
                    && entrySegments[i].Name == "*"
                    && entrySegments[i].Indexes.Count == 0;

                return isTrailingWildcard && pathSegments[i - 1].Indexes.Count > 0;
            }

            if (!SegmentMatches(entrySegments[i], pathSegments[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Matches one entry segment against one path segment. A <c>*</c> name matches any name. The entry's
    /// indexes must each match the path's index at the same position: <c>*</c> matches any index, and a
    /// number matches only that number. An entry without indexes ignores the path's indexes, so
    /// <c>Users.Password</c> matches <c>Users[0].Password</c>. Extra path indexes are allowed, as with a prefix.
    /// </summary>
    private static bool SegmentMatches(PathSegment entry, PathSegment path)
    {
        if (entry.Name != "*" && !entry.Name.Equals(path.Name, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        for (int k = 0; k < entry.Indexes.Count; k++)
        {
            if (k >= path.Indexes.Count)
            {
                return false;
            }

            string wanted = entry.Indexes[k];

            if (wanted != "*" && !wanted.Equals(path.Indexes[k], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Splits a dotted path into segments. Dots inside <c>[...]</c> (such as dictionary keys) do not separate segments.
    /// An empty input yields a single segment with an empty name.
    /// </summary>
    private static List<PathSegment> ParseSegments(string path)
    {
        var segments = new List<PathSegment>();
        int start = 0;
        int depth = 0;

        for (int i = 0; i <= path.Length; i++)
        {
            if (i == path.Length || (path[i] == '.' && depth == 0))
            {
                segments.Add(ParseSegment(path[start..i]));
                start = i + 1;
            }
            else if (path[i] == '[')
            {
                depth++;
            }
            else if (path[i] == ']' && depth > 0)
            {
                depth--;
            }
        }

        return segments;
    }

    /// <summary>
    /// Parses one segment such as <c>Hosts[0][*]</c> into the name <c>Hosts</c> and the indexes <c>0</c> and <c>*</c>.
    /// An unclosed <c>[</c> takes the rest of the text as its index.
    /// </summary>
    private static PathSegment ParseSegment(string text)
    {
        int bracket = text.IndexOf('[');
        string name = bracket < 0 ? text : text[..bracket];
        var indexes = new List<string>();
        int pos = name.Length;

        while (pos < text.Length && text[pos] == '[')
        {
            int close = text.IndexOf(']', pos);
            int end = close < 0 ? text.Length : close;

            indexes.Add(text[(pos + 1)..end]);
            pos = close < 0 ? text.Length : close + 1;
        }

        return new PathSegment(name, indexes);
    }

    /// <summary>One dotted segment of a path: a name and the bracketed indexes that follow it.</summary>
    private sealed record PathSegment(string Name, IReadOnlyList<string> Indexes);
}
