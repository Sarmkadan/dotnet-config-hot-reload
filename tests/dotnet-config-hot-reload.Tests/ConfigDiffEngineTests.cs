using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class ConfigDiffEngineTests
{
    private const int DefaultDepth = 8;

    private sealed class PoolOptions
    {
        public int MinSize { get; set; }

        public int MaxSize { get; set; }
    }

    private sealed class DatabaseOptions
    {
        public string ConnectionString { get; set; } = string.Empty;

        public int Timeout { get; set; }

        public PoolOptions Pool { get; set; } = new();

        public string[] Hosts { get; set; } = Array.Empty<string>();
    }

    private static DatabaseOptions CreateOptions() => new()
    {
        ConnectionString = "Server=db1;Database=app",
        Timeout = 30,
        Pool = new PoolOptions { MinSize = 1, MaxSize = 10 },
        Hosts = new[] { "db1", "db2", "db3" },
    };

    [Fact]
    public void Diff_IdenticalInstances_ReturnsEmptyList()
    {
        DatabaseOptions options = CreateOptions();

        IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff(options, options, DefaultDepth);

        Assert.Empty(changes);
    }

    [Fact]
    public void Diff_EqualButDistinctInstances_ReturnsEmptyList()
    {
        IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff(CreateOptions(), CreateOptions(), DefaultDepth);

        Assert.Empty(changes);
    }

    [Fact]
    public void Diff_ChangedLeaf_ReportsSingleChangeWithOldAndNewValues()
    {
        DatabaseOptions previous = CreateOptions();
        DatabaseOptions current = CreateOptions();
        current.Timeout = 60;

        ConfigPropertyChange change = Assert.Single(ConfigDiffEngine.Diff(previous, current, DefaultDepth));

        Assert.Equal("Timeout", change.Path);
        Assert.Equal(30, change.OldValue);
        Assert.Equal(60, change.NewValue);
    }

    [Fact]
    public void Diff_NestedChange_ReportsDottedPath()
    {
        DatabaseOptions previous = CreateOptions();
        DatabaseOptions current = CreateOptions();
        current.Pool.MaxSize = 20;

        ConfigPropertyChange change = Assert.Single(ConfigDiffEngine.Diff(previous, current, DefaultDepth));

        Assert.Equal("Pool.MaxSize", change.Path);
        Assert.Equal(10, change.OldValue);
        Assert.Equal(20, change.NewValue);
    }

    [Fact]
    public void Diff_NullPrevious_ReportsEveryNonNullPropertyWithNullOldValue()
    {
        DatabaseOptions current = CreateOptions();

        IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff<DatabaseOptions>(null, current, DefaultDepth);

        Assert.All(changes, change => Assert.Null(change.OldValue));
        Assert.Equal(
            new[]
            {
                "ConnectionString",
                "Hosts[0]",
                "Hosts[1]",
                "Hosts[2]",
                "Pool.MaxSize",
                "Pool.MinSize",
                "Timeout",
            },
            changes.Select(change => change.Path));
        Assert.Equal(current.ConnectionString, changes[0].NewValue);
        Assert.Equal(30, changes.Single(change => change.Path == "Timeout").NewValue);
    }

    [Fact]
    public void Diff_ArrayElementChanged_ReportsIndexedPath()
    {
        DatabaseOptions previous = CreateOptions();
        DatabaseOptions current = CreateOptions();
        current.Hosts[1] = "replica";

        ConfigPropertyChange change = Assert.Single(ConfigDiffEngine.Diff(previous, current, DefaultDepth));

        Assert.Equal("Hosts[1]", change.Path);
        Assert.Equal("db2", change.OldValue);
        Assert.Equal("replica", change.NewValue);
    }

    [Fact]
    public void Diff_ArrayGrew_ReportsExtraIndexWithNullOldValue()
    {
        DatabaseOptions previous = CreateOptions();
        DatabaseOptions current = CreateOptions();
        current.Hosts = new[] { "db1", "db2", "db3", "db4" };

        ConfigPropertyChange change = Assert.Single(ConfigDiffEngine.Diff(previous, current, DefaultDepth));

        Assert.Equal("Hosts[3]", change.Path);
        Assert.Null(change.OldValue);
        Assert.Equal("db4", change.NewValue);
    }

    [Fact]
    public void Diff_MaxDepthOne_TreatsNestedObjectAsSingleLeaf()
    {
        DatabaseOptions previous = CreateOptions();
        DatabaseOptions current = CreateOptions();
        current.Pool.MaxSize = 20;

        ConfigPropertyChange change = Assert.Single(ConfigDiffEngine.Diff(previous, current, maxDepth: 1));

        Assert.Equal("Pool", change.Path);
        Assert.Same(previous.Pool, change.OldValue);
        Assert.Same(current.Pool, change.NewValue);
    }

    [Fact]
    public void Diff_ResultsAreOrderedByPath()
    {
        DatabaseOptions previous = CreateOptions();
        DatabaseOptions current = CreateOptions();
        current.Timeout = 60;
        current.Pool.MaxSize = 20;
        current.Hosts[0] = "primary";
        current.ConnectionString = "Server=db2;Database=app";

        IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff(previous, current, DefaultDepth);

        Assert.Equal(
            new[] { "ConnectionString", "Hosts[0]", "Pool.MaxSize", "Timeout" },
            changes.Select(change => change.Path));
    }

    [Fact]
    public void Diff_NegativeMaxDepth_Throws()
    {
        DatabaseOptions options = CreateOptions();

        Assert.Throws<ArgumentOutOfRangeException>(() => ConfigDiffEngine.Diff(options, options, maxDepth: -1));
    }
}
