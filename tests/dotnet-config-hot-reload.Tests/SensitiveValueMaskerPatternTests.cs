using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class SensitiveValueMaskerPatternTests
{
    private static HashSet<string> Paths(params string[] entries) =>
        new(entries, StringComparer.OrdinalIgnoreCase);

    private static bool IsMasked(string path, string entry)
    {
        var changes = new[] { new ConfigPropertyChange(path, "old", "new") };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths(entry));

        return Equals(result[0].OldValue, SensitiveValueMasker.Mask);
    }

    [Fact]
    public void Apply_EntryWithoutIndex_MasksPropertyOfEveryElement()
    {
        var changes = new[]
        {
            new ConfigPropertyChange("Users[0].Password", "p0", "p1"),
            new ConfigPropertyChange("Users[12].Password", "p2", "p3"),
            new ConfigPropertyChange("Users[0].Name", "n0", "n1"),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("Users.Password"));

        Assert.Equal(SensitiveValueMasker.Mask, result[0].OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, result[0].NewValue);
        Assert.Equal(SensitiveValueMasker.Mask, result[1].OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, result[1].NewValue);
        Assert.Equal("n0", result[2].OldValue);
        Assert.Equal("n1", result[2].NewValue);
    }

    [Fact]
    public void Apply_ExplicitIndexWildcard_MasksEveryElement()
    {
        Assert.True(IsMasked("Users[0].Password", "Users[*].Password"));
        Assert.True(IsMasked("Users[7].Password", "Users[*].Password"));
        Assert.False(IsMasked("Users[0].Name", "Users[*].Password"));
    }

    [Fact]
    public void Apply_ExplicitIndex_MasksOnlyThatElement()
    {
        Assert.False(IsMasked("Users[0].Password", "Users[1].Password"));
        Assert.True(IsMasked("Users[1].Password", "Users[1].Password"));
    }

    [Fact]
    public void Apply_StarSegment_MatchesAnySingleName()
    {
        var changes = new[]
        {
            new ConfigPropertyChange("Db.Password", "a", "b"),
            new ConfigPropertyChange("Cache.Password", "c", "d"),
            new ConfigPropertyChange("Db.Pool.Password", "e", "f"),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("*.Password"));

        Assert.Equal(SensitiveValueMasker.Mask, result[0].OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, result[0].NewValue);
        Assert.Equal(SensitiveValueMasker.Mask, result[1].OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, result[1].NewValue);
        Assert.Equal("e", result[2].OldValue);
        Assert.Equal("f", result[2].NewValue);
    }

    [Fact]
    public void Apply_LoneStar_MasksEverything()
    {
        var changes = new[]
        {
            new ConfigPropertyChange("Logging.Level", "Info", "Debug"),
            new ConfigPropertyChange("Users[0].Password", "p0", "p1"),
            new ConfigPropertyChange("Secrets", "s0", "s1"),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("*"));

        Assert.All(result, change =>
        {
            Assert.Equal(SensitiveValueMasker.Mask, change.OldValue);
            Assert.Equal(SensitiveValueMasker.Mask, change.NewValue);
        });
    }

    [Fact]
    public void Apply_SharedNamePrefix_StillNotMasked()
    {
        Assert.False(IsMasked("PoolSize", "Pool"));
    }
}
