using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class SensitiveValueMaskerTests
{
    private static HashSet<string> Paths(params string[] entries) =>
        new(entries, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Apply_ExactPathMatch_MasksOldAndNewValues()
    {
        var changes = new[]
        {
            new ConfigPropertyChange("Database.ConnectionString", "Server=old", "Server=new"),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("Database.ConnectionString"));

        ConfigPropertyChange change = Assert.Single(result);
        Assert.Equal("Database.ConnectionString", change.Path);
        Assert.Equal(SensitiveValueMasker.Mask, change.OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, change.NewValue);
    }

    [Fact]
    public void Apply_PathMatch_IsCaseInsensitive()
    {
        var changes = new[]
        {
            new ConfigPropertyChange("Database.ConnectionString", "Server=old", "Server=new"),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("database.connectionstring"));

        ConfigPropertyChange change = Assert.Single(result);
        Assert.Equal(SensitiveValueMasker.Mask, change.OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, change.NewValue);
    }

    [Fact]
    public void Apply_PrefixEntry_MasksNestedPathsButNotSharedNamePrefix()
    {
        var changes = new[]
        {
            new ConfigPropertyChange("Database.ConnectionString", "a", "b"),
            new ConfigPropertyChange("Database.Hosts[0]", "db1", "db2"),
            new ConfigPropertyChange("DatabaseName", "app", "app2"),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("Database"));

        Assert.Equal(3, result.Count);
        Assert.Equal(SensitiveValueMasker.Mask, result[0].OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, result[0].NewValue);
        Assert.Equal(SensitiveValueMasker.Mask, result[1].OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, result[1].NewValue);
        Assert.Equal("app", result[2].OldValue);
        Assert.Equal("app2", result[2].NewValue);
    }

    [Fact]
    public void Apply_WildcardEntry_MasksDescendants()
    {
        var changes = new[]
        {
            new ConfigPropertyChange("Secrets.ApiKey", "old-key", "new-key"),
            new ConfigPropertyChange("Secrets.Tokens[1].Value", "t1", "t2"),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("Secrets.*"));

        Assert.All(result, change =>
        {
            Assert.Equal(SensitiveValueMasker.Mask, change.OldValue);
            Assert.Equal(SensitiveValueMasker.Mask, change.NewValue);
        });
    }

    [Fact]
    public void Apply_WildcardEntry_DoesNotMaskPrefixItself()
    {
        var changes = new[]
        {
            new ConfigPropertyChange("Secrets", "old", "new"),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("Secrets.*"));

        Assert.Same(changes, result);
    }

    [Fact]
    public void Apply_NullValues_StayNull()
    {
        var changes = new[]
        {
            new ConfigPropertyChange("Database.ConnectionString", null, "Server=new"),
            new ConfigPropertyChange("Database.Timeout", "Server=old", null),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("Database"));

        Assert.Null(result[0].OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, result[0].NewValue);
        Assert.Equal(SensitiveValueMasker.Mask, result[1].OldValue);
        Assert.Null(result[1].NewValue);
    }

    [Fact]
    public void Apply_UntouchedChanges_KeepValuesAndOrder()
    {
        var first = new ConfigPropertyChange("Logging.Level", "Info", "Debug");
        var secret = new ConfigPropertyChange("Secrets.Password", "p1", "p2");
        var last = new ConfigPropertyChange("Pool.MaxSize", 10, 20);
        var changes = new[] { first, secret, last };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("Secrets"));

        Assert.Equal(3, result.Count);
        Assert.Same(first, result[0]);
        Assert.Equal(SensitiveValueMasker.Mask, result[1].OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, result[1].NewValue);
        Assert.Same(last, result[2]);
        Assert.Equal(10, result[2].OldValue);
        Assert.Equal(20, result[2].NewValue);
    }

    [Fact]
    public void Apply_NothingMatches_ReturnsSameInstance()
    {
        var changes = new[]
        {
            new ConfigPropertyChange("Logging.Level", "Info", "Debug"),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("Secrets"));

        Assert.Same(changes, result);
    }

    [Fact]
    public void Apply_EmptySensitiveSet_ReturnsSameInstance()
    {
        var changes = new[]
        {
            new ConfigPropertyChange("Database.ConnectionString", "Server=old", "Server=new"),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths());

        Assert.Same(changes, result);
    }
}
