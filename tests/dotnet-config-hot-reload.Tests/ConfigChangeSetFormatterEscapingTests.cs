using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class ConfigChangeSetFormatterEscapingTests
{
    private sealed class TestOptions
    {
        public string Name { get; set; } = "test";
    }

    private sealed class MultilineToString
    {
        public override string ToString() => "line1\nline2";
    }

    private static readonly DateTimeOffset FixedTimestamp = new(2026, 10, 24, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Describe_StringWithNewline_StaysOnOneLine()
    {
        var change = new ConfigPropertyChange("Name", null, "a\nb");

        string line = ConfigChangeSetFormatter.Describe(change);

        Assert.Equal("Name: <null> -> \"a\\nb\"", line);
        Assert.DoesNotContain('\n', line);
        Assert.DoesNotContain('\r', line);
    }

    [Fact]
    public void Describe_StringWithQuoteAndBackslash_IsEscaped()
    {
        var change = new ConfigPropertyChange("Name", null, @"say ""hi"" \ now");

        string line = ConfigChangeSetFormatter.Describe(change);

        Assert.Equal(@"Name: <null> -> ""say \""hi\"" \\ now""", line);
    }

    [Fact]
    public void Describe_ControlCharacter_RendersUnicodeEscape()
    {
        var change = new ConfigPropertyChange("Name", null, "\u001B");

        string line = ConfigChangeSetFormatter.Describe(change);

        Assert.Equal(@"Name: <null> -> ""\u001B""", line);
    }

    [Fact]
    public void Format_MaliciousValue_LineCountEqualsChangeCountPlusHeader()
    {
        var change = new ConfigChangeSet<TestOptions>(
            new TestOptions(),
            new TestOptions(),
            7,
            [
                new ConfigPropertyChange("Name", "ok\n2026-01-01 00:00:00 [INF] Config reloaded to v99", "x"),
                new ConfigPropertyChange("Other", "a -> b", "c\r\nd"),
            ],
            FixedTimestamp);

        string[] lines = ConfigChangeSetFormatter.Format(change).Split(Environment.NewLine);

        Assert.Equal(3, lines.Length);
        Assert.StartsWith("Config reloaded to v7 ", lines[0]);
        Assert.StartsWith("v7 Name: \"ok\\n2026-01-01 00:00:00 [INF] Config reloaded to v99\" -> \"x\"", lines[1]);
        Assert.Equal("v7 Other: \"a -> b\" -> \"c\\r\\nd\"", lines[2]);
    }

    [Fact]
    public void Describe_DateTimeOffset_UsesRoundTripFormat()
    {
        var value = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(2));
        var change = new ConfigPropertyChange("Start", null, value);

        string line = ConfigChangeSetFormatter.Describe(change);

        Assert.Equal("Start: <null> -> 2026-01-02T03:04:05.0000000+02:00", line);
    }

    [Fact]
    public void Describe_DateTimeUtc_UsesRoundTripFormat()
    {
        var value = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var change = new ConfigPropertyChange("Start", null, value);

        string line = ConfigChangeSetFormatter.Describe(change);

        Assert.EndsWith("2026-01-02T03:04:05.0000000Z", line);
    }

    [Fact]
    public void Describe_PlainString_Unchanged()
    {
        var change = new ConfigPropertyChange("Name", null, "db1");

        string line = ConfigChangeSetFormatter.Describe(change);

        Assert.Equal("Name: <null> -> \"db1\"", line);
    }

    [Fact]
    public void Describe_ObjectWhoseToStringHasNewline_IsEscaped()
    {
        var change = new ConfigPropertyChange("Name", null, new MultilineToString());

        string line = ConfigChangeSetFormatter.Describe(change);

        Assert.Equal(@"Name: <null> -> line1\nline2", line);
    }
}
