using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class ConfigDiffEngineOrderingTests
{
    private const int DefaultDepth = 8;

    private sealed class HostOptions
    {
        public string[] Hosts { get; set; } = Array.Empty<string>();
    }

    private sealed class MixedOptions
    {
        public string Alpha { get; set; } = string.Empty;

        public string[] Hosts { get; set; } = Array.Empty<string>();

        public string Zeta { get; set; } = string.Empty;
    }

    private sealed class ItemOptions
    {
        public string Name { get; set; } = string.Empty;

        public int Size { get; set; }
    }

    private sealed class ItemListOptions
    {
        public ItemOptions[] Items { get; set; } = Array.Empty<ItemOptions>();
    }

    [Fact]
    public void Diff_TwelveChangedElements_AreOrderedNumerically()
    {
        var previous = new HostOptions { Hosts = Enumerable.Range(0, 12).Select(i => $"old{i}").ToArray() };
        var current = new HostOptions { Hosts = Enumerable.Range(0, 12).Select(i => $"new{i}").ToArray() };

        IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff(previous, current, DefaultDepth);

        Assert.Equal(
            Enumerable.Range(0, 12).Select(i => $"Hosts[{i}]"),
            changes.Select(change => change.Path));
    }

    [Fact]
    public void Diff_MixedProperties_KeepOrdinalOrderBetweenNames()
    {
        var previous = new MixedOptions { Alpha = "a", Hosts = new[] { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10" }, Zeta = "z" };
        var current = new MixedOptions { Alpha = "b", Hosts = new[] { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9x", "10x" }, Zeta = "y" };

        IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff(previous, current, DefaultDepth);

        Assert.Equal(
            new[] { "Alpha", "Hosts[9]", "Hosts[10]", "Zeta" },
            changes.Select(change => change.Path));
    }

    [Fact]
    public void Diff_NestedIndexedObjects_OrderByOuterIndexThenMember()
    {
        var previous = new ItemListOptions { Items = Enumerable.Range(0, 11).Select(_ => new ItemOptions { Name = "n", Size = 1 }).ToArray() };
        var current = new ItemListOptions { Items = Enumerable.Range(0, 11).Select(_ => new ItemOptions { Name = "n", Size = 1 }).ToArray() };
        current.Items[10].Name = "changed";
        current.Items[2].Name = "changed";
        current.Items[2].Size = 2;

        IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff(previous, current, DefaultDepth);

        Assert.Equal(
            new[] { "Items[2].Name", "Items[2].Size", "Items[10].Name" },
            changes.Select(change => change.Path));
    }
}
