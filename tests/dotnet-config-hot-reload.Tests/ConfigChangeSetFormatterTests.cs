using System.Globalization;
using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class ConfigChangeSetFormatterTests
{
    private sealed class TestOptions
    {
        public string Name { get; set; } = "test";
    }

    private static readonly TestOptions Previous = new() { Name = "prev" };
    private static readonly TestOptions Current = new() { Name = "curr" };
    private static readonly DateTimeOffset FixedTimestamp = new(2026, 10, 24, 12, 0, 0, TimeSpan.Zero);

    private static ConfigChangeSet<TestOptions> CreateChangeSet(long version, params ConfigPropertyChange[] changes) =>
        new(Previous, Current, version, changes, FixedTimestamp);

    [Fact]
    public void FormatLines_NumericChange_RendersVersionedLine()
    {
        var change = CreateChangeSet(2, new ConfigPropertyChange("Pool.MaxSize", 10, 20));

        string[] lines = ConfigChangeSetFormatter.FormatLines(change).ToArray();

        Assert.Equal(["v2 Pool.MaxSize: 10 -> 20"], lines);
    }

    [Fact]
    public void FormatLines_StringChange_WrapsValuesInDoubleQuotes()
    {
        var change = CreateChangeSet(3, new ConfigPropertyChange("Name", "old", "new"));

        string[] lines = ConfigChangeSetFormatter.FormatLines(change).ToArray();

        Assert.Equal(["v3 Name: \"old\" -> \"new\""], lines);
    }

    [Fact]
    public void Describe_NullValues_RenderAsNullMarker()
    {
        var change = new ConfigPropertyChange("Name", null, "x");

        string line = ConfigChangeSetFormatter.Describe(change);

        Assert.Equal("Name: <null> -> \"x\"", line);
    }

    [Fact]
    public void FormatLines_DecimalAndDouble_UseInvariantCultureRegardlessOfCurrentCulture()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            var change = CreateChangeSet(
                1,
                new ConfigPropertyChange("Rate.Decimal", 0.25m, 1234.5m),
                new ConfigPropertyChange("Rate.Double", 0.25d, 1.5d));

            string[] lines = ConfigChangeSetFormatter.FormatLines(change).ToArray();

            Assert.Equal(
                [
                    "v1 Rate.Decimal: 0.25 -> 1234.5",
                    "v1 Rate.Double: 0.25 -> 1.5",
                ],
                lines);
            Assert.All(lines, line => Assert.DoesNotContain(",", line));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void Format_StartsWithHeaderContainingVersionAndChangeCount_ThenOneLinePerChange()
    {
        var change = CreateChangeSet(
            2,
            new ConfigPropertyChange("Pool.MaxSize", 10, 20),
            new ConfigPropertyChange("Name", "old", "new"));

        string[] lines = ConfigChangeSetFormatter.Format(change).Split(Environment.NewLine);

        Assert.Equal(3, lines.Length);
        Assert.StartsWith("Config reloaded to v2 ", lines[0]);
        Assert.Contains("(2 change(s))", lines[0]);
        Assert.Equal("v2 Pool.MaxSize: 10 -> 20", lines[1]);
        Assert.Equal("v2 Name: \"old\" -> \"new\"", lines[2]);
    }

    [Fact]
    public void Format_EmptyChanges_ReturnsOnlyHeader()
    {
        var change = CreateChangeSet(4);

        string output = ConfigChangeSetFormatter.Format(change);

        Assert.Equal(
            "Config reloaded to v4 at 2026-10-24T12:00:00.0000000+00:00 (0 change(s))",
            output);
        Assert.Empty(ConfigChangeSetFormatter.FormatLines(change));
    }

    [Fact]
    public void Describe_OmitsVersionPrefix()
    {
        var change = new ConfigPropertyChange("Pool.MaxSize", 10, 20);

        string line = ConfigChangeSetFormatter.Describe(change);

        Assert.Equal("Pool.MaxSize: 10 -> 20", line);
    }
}
