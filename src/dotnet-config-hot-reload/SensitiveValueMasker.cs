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

            if (!IsMaskedPath(change.Path, sensitivePaths)
                || (change.OldValue is null && change.NewValue is null))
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

            if (entry.EndsWith(".*", StringComparison.Ordinal))
            {
                string prefix = entry[..^2];

                if (IsDescendantOf(path, prefix))
                {
                    return true;
                }
            }
            else if (path.Equals(entry, StringComparison.OrdinalIgnoreCase) || IsDescendantOf(path, entry))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="path"/> is nested beneath <paramref name="prefix"/>,
    /// i.e. it continues with <c>.</c> or <c>[</c> after the prefix. The comparison ignores case.
    /// </summary>
    private static bool IsDescendantOf(string path, string prefix)
    {
        if (path.Length <= prefix.Length || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        char next = path[prefix.Length];
        return next == '.' || next == '[';
    }
}
