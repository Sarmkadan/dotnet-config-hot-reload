using System.Globalization;
using System.Text;

namespace ConfigHotReload;

/// <summary>
/// Renders <see cref="ConfigChangeSet{TOptions}"/> and <see cref="ConfigPropertyChange"/> as human-readable text,
/// e.g. <c>v3 Database.Pool.MaxSize: 10 -> 20</c>.
/// </summary>
/// <remarks>
/// Values are rendered as follows: <c>null</c> becomes <c>&lt;null&gt;</c>, strings are wrapped in double quotes,
/// <see cref="IFormattable"/> values use <see cref="CultureInfo.InvariantCulture"/>, and anything else uses its
/// <see cref="object.ToString"/>. Sensitive values are expected to be masked before they reach the formatter.
/// </remarks>
public static class ConfigChangeSetFormatter
{
    private const string NullText = "<null>";

    /// <summary>
    /// Formats a whole reload as a multi-line report: a header line followed by one line per property change.
    /// </summary>
    /// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
    /// <param name="change">The reload to format.</param>
    /// <returns>
    /// The header <c>Config reloaded to v{Version} at {Timestamp:O} ({Changes.Count} change(s))</c>, followed by
    /// each line from <see cref="FormatLines{TOptions}(ConfigChangeSet{TOptions})"/>. Lines are joined with
    /// <see cref="Environment.NewLine"/>. When there are no changes, only the header is returned.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="change"/> is null.</exception>
    public static string Format<TOptions>(ConfigChangeSet<TOptions> change) where TOptions : class
    {
        ArgumentNullException.ThrowIfNull(change);

        var lines = new List<string>
        {
            FormattableString.Invariant($"Config reloaded to v{change.Version} at {change.Timestamp:O} ({change.Changes.Count} change(s))"),
        };
        lines.AddRange(FormatLines(change));

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// Formats each property change in a reload as <c>v{Version} {Path}: {OldValue} -> {NewValue}</c>.
    /// </summary>
    /// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
    /// <param name="change">The reload whose changes should be formatted.</param>
    /// <returns>One line per change, in the order of <see cref="ConfigChangeSet{TOptions}.Changes"/>. Empty when there are no changes.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="change"/> is null.</exception>
    public static IEnumerable<string> FormatLines<TOptions>(ConfigChangeSet<TOptions> change) where TOptions : class
    {
        // Not an iterator itself, so the null check runs at call time rather than on first enumeration.
        ArgumentNullException.ThrowIfNull(change);

        return FormatLinesCore(change);
    }

    private static IEnumerable<string> FormatLinesCore<TOptions>(ConfigChangeSet<TOptions> change) where TOptions : class
    {
        string prefix = FormattableString.Invariant($"v{change.Version} ");

        foreach (ConfigPropertyChange property in change.Changes)
        {
            yield return prefix + Describe(property);
        }
    }

    /// <summary>
    /// Describes a single property change without a version prefix: <c>{Path}: {OldValue} -> {NewValue}</c>.
    /// </summary>
    /// <param name="change">The property change to describe.</param>
    /// <returns>The rendered line.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="change"/> is null.</exception>
    public static string Describe(ConfigPropertyChange change)
    {
        ArgumentNullException.ThrowIfNull(change);

        return $"{change.Path}: {RenderValue(change.OldValue)} -> {RenderValue(change.NewValue)}";
    }

    private static string RenderValue(object? value)
    {
        return value switch
        {
            null => NullText,
            string text => QuoteAndEscape(text),
            DateTime dateTime => dateTime.ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("O", CultureInfo.InvariantCulture),
            DateOnly dateOnly => dateOnly.ToString("O", CultureInfo.InvariantCulture),
            TimeOnly timeOnly => timeOnly.ToString("O", CultureInfo.InvariantCulture),
            IFormattable formattable => EscapeControls(formattable.ToString(null, CultureInfo.InvariantCulture)),
            _ => EscapeControls(value.ToString() ?? NullText),
        };
    }

    private static string QuoteAndEscape(string text)
    {
        if (!NeedsEscape(text, quoted: true))
        {
            return $"\"{text}\"";
        }

        var builder = new StringBuilder(text.Length + 8);
        builder.Append('"');
        foreach (char c in text)
        {
            AppendEscaped(builder, c, quoted: true);
        }

        return builder.Append('"').ToString();
    }

    private static string EscapeControls(string text)
    {
        if (!NeedsEscape(text, quoted: false))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length + 8);
        foreach (char c in text)
        {
            AppendEscaped(builder, c, quoted: false);
        }

        return builder.ToString();
    }

    private static bool NeedsEscape(string text, bool quoted)
    {
        foreach (char c in text)
        {
            if (IsUnsafe(c) || (quoted && (c == '"' || c == '\\')))
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendEscaped(StringBuilder builder, char c, bool quoted)
    {
        switch (c)
        {
            case '\\' when quoted:
                builder.Append("\\\\");
                break;
            case '"' when quoted:
                builder.Append("\\\"");
                break;
            case '\n':
                builder.Append("\\n");
                break;
            case '\r':
                builder.Append("\\r");
                break;
            case '\t':
                builder.Append("\\t");
                break;
            default:
                if (IsUnsafe(c))
                {
                    builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                }
                else
                {
                    builder.Append(c);
                }

                break;
        }
    }

    // Control characters plus the Unicode line and paragraph separators, which some log viewers also break on.
    private static bool IsUnsafe(char c) => char.IsControl(c) || c == '\u2028' || c == '\u2029';
}
