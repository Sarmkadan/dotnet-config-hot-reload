using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class ConfigDiffEngineSurplusElementTests
{
    private const int DefaultDepth = 8;

    private sealed class UserOptions
    {
        public string Name { get; set; } = string.Empty;

        public string Password { get; set; } = string.Empty;
    }

    private sealed class UserListOptions
    {
        public List<UserOptions> Users { get; set; } = new();
    }

    private sealed class HostListOptions
    {
        public List<string> Hosts { get; set; } = new();
    }

    private static UserListOptions CreateUsers(params (string Name, string Password)[] users) => new()
    {
        Users = users.Select(user => new UserOptions { Name = user.Name, Password = user.Password }).ToList(),
    };

    [Fact]
    public void Diff_ObjectElementAdded_ReportsEachPropertyWithNullOldValue()
    {
        UserListOptions previous = CreateUsers(("alice", "pw1"));
        UserListOptions current = CreateUsers(("alice", "pw1"), ("bob", "pw2"));

        IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff(previous, current, DefaultDepth);

        Assert.Equal(2, changes.Count);
        Assert.DoesNotContain(changes, change => change.Path == "Users[1]");
        ConfigPropertyChange name = Assert.Single(changes, change => change.Path == "Users[1].Name");
        Assert.Null(name.OldValue);
        Assert.Equal("bob", name.NewValue);
        ConfigPropertyChange password = Assert.Single(changes, change => change.Path == "Users[1].Password");
        Assert.Null(password.OldValue);
        Assert.Equal("pw2", password.NewValue);
    }

    [Fact]
    public void Diff_ObjectElementRemoved_ReportsEachPropertyWithNullNewValue()
    {
        UserListOptions previous = CreateUsers(("alice", "pw1"), ("bob", "pw2"));
        UserListOptions current = CreateUsers(("alice", "pw1"));

        IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff(previous, current, DefaultDepth);

        Assert.Equal(2, changes.Count);
        Assert.DoesNotContain(changes, change => change.Path == "Users[1]");
        ConfigPropertyChange name = Assert.Single(changes, change => change.Path == "Users[1].Name");
        Assert.Equal("bob", name.OldValue);
        Assert.Null(name.NewValue);
        ConfigPropertyChange password = Assert.Single(changes, change => change.Path == "Users[1].Password");
        Assert.Equal("pw2", password.OldValue);
        Assert.Null(password.NewValue);
    }

    [Fact]
    public void Diff_StringElementAdded_StillReportsWholeElement()
    {
        var previous = new HostListOptions { Hosts = new List<string> { "db1", "db2", "db3" } };
        var current = new HostListOptions { Hosts = new List<string> { "db1", "db2", "db3", "db4" } };

        ConfigPropertyChange change = Assert.Single(ConfigDiffEngine.Diff(previous, current, DefaultDepth));

        Assert.Equal("Hosts[3]", change.Path);
        Assert.Null(change.OldValue);
        Assert.Equal("db4", change.NewValue);
    }

    [Fact]
    public void Diff_AddedElement_MaskerHidesNestedSecret()
    {
        UserListOptions previous = CreateUsers(("alice", "pw1"));
        UserListOptions current = CreateUsers(("alice", "pw1"), ("bob", "pw2"));
        var sensitivePaths = new HashSet<string>(new[] { "Users[1].Password" }, StringComparer.OrdinalIgnoreCase);

        IReadOnlyList<ConfigPropertyChange> masked = SensitiveValueMasker.Apply(
            ConfigDiffEngine.Diff(previous, current, DefaultDepth),
            sensitivePaths);

        ConfigPropertyChange password = Assert.Single(masked, change => change.Path == "Users[1].Password");
        Assert.Null(password.OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, password.NewValue);
        ConfigPropertyChange name = Assert.Single(masked, change => change.Path == "Users[1].Name");
        Assert.Equal("bob", name.NewValue);
    }
}
