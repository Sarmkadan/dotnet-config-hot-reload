using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class SensitiveValueMaskerAncestorTests
{
    private sealed class CredentialsOptions
    {
        public string Username { get; set; } = string.Empty;

        public string Password { get; set; } = string.Empty;
    }

    private sealed class TokenBag
    {
        public string Primary { get; set; } = string.Empty;
    }

    private sealed class PoolOptions
    {
        public int MaxSize { get; set; }
    }

    private sealed class RootOptions
    {
        public CredentialsOptions? Credentials { get; set; }

        public PoolOptions? Pool { get; set; }
    }

    private static HashSet<string> Paths(params string[] entries) =>
        new(entries, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Apply_ObjectChangeAboveSensitivePath_IsMasked()
    {
        var changes = new[]
        {
            new ConfigPropertyChange(
                "Credentials",
                new CredentialsOptions { Username = "svc", Password = "old-secret" },
                new CredentialsOptions { Username = "svc", Password = "new-secret" }),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("Credentials.Password"));

        ConfigPropertyChange change = Assert.Single(result);
        Assert.Equal("Credentials", change.Path);
        Assert.Equal(SensitiveValueMasker.Mask, change.OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, change.NewValue);
    }

    [Fact]
    public void Apply_ObjectChangeAboveWildcardEntry_IsMasked()
    {
        var changes = new[]
        {
            new ConfigPropertyChange("Tokens", new TokenBag { Primary = "old" }, new TokenBag { Primary = "new" }),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("Tokens.*"));

        ConfigPropertyChange change = Assert.Single(result);
        Assert.Equal(SensitiveValueMasker.Mask, change.OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, change.NewValue);
    }

    [Fact]
    public void Apply_ScalarChangeAtWildcardRoot_IsNotMasked()
    {
        var changes = new[]
        {
            new ConfigPropertyChange("Tokens", "a", "b"),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("Tokens.*"));

        Assert.Same(changes, result);
    }

    [Fact]
    public void Apply_ObjectChangeUnrelatedToEntries_IsNotMasked()
    {
        var oldPool = new PoolOptions { MaxSize = 10 };
        var newPool = new PoolOptions { MaxSize = 20 };
        var changes = new[]
        {
            new ConfigPropertyChange("Pool", oldPool, newPool),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("Credentials.Password"));

        Assert.Same(changes, result);
    }

    [Fact]
    public void Apply_ObjectAddedAboveSensitivePath_KeepsNullSide()
    {
        var changes = new[]
        {
            new ConfigPropertyChange(
                "Credentials",
                null,
                new CredentialsOptions { Password = "new-secret" }),
        };

        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("Credentials.Password"));

        ConfigPropertyChange change = Assert.Single(result);
        Assert.Null(change.OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, change.NewValue);
    }

    [Fact]
    public void Diff_MaxDepthOne_ThenApply_DoesNotExposeNestedSecret()
    {
        var previous = new RootOptions { Credentials = new CredentialsOptions { Password = "old-secret" } };
        var current = new RootOptions { Credentials = new CredentialsOptions { Password = "new-secret" } };

        IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff(previous, current, maxDepth: 1);
        IReadOnlyList<ConfigPropertyChange> result = SensitiveValueMasker.Apply(changes, Paths("Credentials.Password"));

        ConfigPropertyChange change = Assert.Single(result);
        Assert.Equal("Credentials", change.Path);
        Assert.Equal(SensitiveValueMasker.Mask, change.OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, change.NewValue);
    }
}
