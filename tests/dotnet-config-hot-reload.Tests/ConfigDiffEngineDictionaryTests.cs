using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class ConfigDiffEngineDictionaryTests
{
    private const int DefaultDepth = 8;

    private sealed class LabelOptions
    {
        public Dictionary<string, string>? Labels { get; set; }
    }

    private sealed class PoolOptions
    {
        public int MaxSize { get; set; }
    }

    private sealed class PoolsOptions
    {
        public Dictionary<string, PoolOptions>? Pools { get; set; }
    }

    [Fact]
    public void Diff_DictionaryKeyAdded_ReportsOnlyThatKey()
    {
        var previous = new LabelOptions { Labels = new Dictionary<string, string> { ["b"] = "1" } };
        var current = new LabelOptions { Labels = new Dictionary<string, string> { ["a"] = "0", ["b"] = "1" } };

        ConfigPropertyChange change = Assert.Single(ConfigDiffEngine.Diff(previous, current, DefaultDepth));

        Assert.Equal("Labels[a]", change.Path);
        Assert.Null(change.OldValue);
        Assert.Equal("0", change.NewValue);
    }

    [Fact]
    public void Diff_DictionaryValueChanged_ReportsKeyedPath()
    {
        var previous = new LabelOptions { Labels = new Dictionary<string, string> { ["env"] = "dev" } };
        var current = new LabelOptions { Labels = new Dictionary<string, string> { ["env"] = "prod" } };

        ConfigPropertyChange change = Assert.Single(ConfigDiffEngine.Diff(previous, current, DefaultDepth));

        Assert.Equal("Labels[env]", change.Path);
        Assert.Equal("dev", change.OldValue);
        Assert.Equal("prod", change.NewValue);
    }

    [Fact]
    public void Diff_DictionaryKeyRemoved_ReportsNullNewValue()
    {
        var previous = new LabelOptions { Labels = new Dictionary<string, string> { ["a"] = "0", ["b"] = "1" } };
        var current = new LabelOptions { Labels = new Dictionary<string, string> { ["b"] = "1" } };

        ConfigPropertyChange change = Assert.Single(ConfigDiffEngine.Diff(previous, current, DefaultDepth));

        Assert.Equal("Labels[a]", change.Path);
        Assert.Equal("0", change.OldValue);
        Assert.Null(change.NewValue);
    }

    [Fact]
    public void Diff_DictionaryOfObjects_RecursesIntoValue()
    {
        var previous = new PoolsOptions
        {
            Pools = new Dictionary<string, PoolOptions> { ["main"] = new PoolOptions { MaxSize = 10 } },
        };
        var current = new PoolsOptions
        {
            Pools = new Dictionary<string, PoolOptions> { ["main"] = new PoolOptions { MaxSize = 20 } },
        };

        ConfigPropertyChange change = Assert.Single(ConfigDiffEngine.Diff(previous, current, DefaultDepth));

        Assert.Equal("Pools[main].MaxSize", change.Path);
        Assert.Equal(10, change.OldValue);
        Assert.Equal(20, change.NewValue);
    }

    [Fact]
    public void Diff_DictionaryInsertionOrderDiffers_ReturnsEmpty()
    {
        var previous = new LabelOptions { Labels = new Dictionary<string, string> { ["a"] = "0", ["b"] = "1" } };
        var current = new LabelOptions { Labels = new Dictionary<string, string> { ["b"] = "1", ["a"] = "0" } };

        IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff(previous, current, DefaultDepth);

        Assert.Empty(changes);
    }

    [Fact]
    public void Diff_NullDictionaryToPopulated_ReportsEachKey()
    {
        var previous = new LabelOptions { Labels = null };
        var current = new LabelOptions { Labels = new Dictionary<string, string> { ["a"] = "0", ["b"] = "1" } };

        IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff(previous, current, DefaultDepth);

        Assert.Collection(
            changes,
            first =>
            {
                Assert.Equal("Labels[a]", first.Path);
                Assert.Null(first.OldValue);
                Assert.Equal("0", first.NewValue);
            },
            second =>
            {
                Assert.Equal("Labels[b]", second.Path);
                Assert.Null(second.OldValue);
                Assert.Equal("1", second.NewValue);
            });
    }
}
