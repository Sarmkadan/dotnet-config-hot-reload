using System.Net;
using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class ConfigDiffEngineFrameworkTypeTests
{
    private const int DefaultDepth = 8;

    private sealed class FrameworkValuesOptions
    {
        public Uri? Endpoint { get; set; }

        public Version? MinVersion { get; set; }

        public IPAddress? Bind { get; set; }
    }

    private sealed class PoolOptions
    {
        public int MaxSize { get; set; }
    }

    private sealed class NestedPoolOptions
    {
        public PoolOptions? Pool { get; set; }
    }

    [Fact]
    public void Diff_RelativeUriChanged_ReportsSingleLeafWithoutThrowing()
    {
        var previousUri = new Uri("/a", UriKind.Relative);
        var currentUri = new Uri("/b", UriKind.Relative);
        var previous = new FrameworkValuesOptions { Endpoint = previousUri };
        var current = new FrameworkValuesOptions { Endpoint = currentUri };

        ConfigPropertyChange change = Assert.Single(ConfigDiffEngine.Diff(previous, current, DefaultDepth));

        Assert.Equal("Endpoint", change.Path);
        Assert.Same(previousUri, change.OldValue);
        Assert.Same(currentUri, change.NewValue);
    }

    [Fact]
    public void Diff_AbsoluteUriHostChanged_ReportsSingleChange()
    {
        var previous = new FrameworkValuesOptions { Endpoint = new Uri("https://a/") };
        var current = new FrameworkValuesOptions { Endpoint = new Uri("https://b/") };

        ConfigPropertyChange change = Assert.Single(ConfigDiffEngine.Diff(previous, current, DefaultDepth));

        Assert.Equal("Endpoint", change.Path);
    }

    [Fact]
    public void Diff_EqualUrisDistinctInstances_ReturnsEmpty()
    {
        var previous = new FrameworkValuesOptions { Endpoint = new Uri("https://a/") };
        var current = new FrameworkValuesOptions { Endpoint = new Uri("https://a/") };

        Assert.Empty(ConfigDiffEngine.Diff(previous, current, DefaultDepth));
    }

    [Fact]
    public void Diff_VersionChanged_ReportsSingleLeaf()
    {
        var previous = new FrameworkValuesOptions { MinVersion = new Version(1, 2) };
        var current = new FrameworkValuesOptions { MinVersion = new Version(1, 3) };

        ConfigPropertyChange change = Assert.Single(ConfigDiffEngine.Diff(previous, current, DefaultDepth));

        Assert.Equal("MinVersion", change.Path);
        Assert.Equal(new Version(1, 2), change.OldValue);
        Assert.Equal(new Version(1, 3), change.NewValue);
    }

    [Fact]
    public void Diff_IpAddressUnchanged_ReturnsEmpty()
    {
        var previous = new FrameworkValuesOptions { Bind = IPAddress.Parse("10.0.0.1") };
        var current = new FrameworkValuesOptions { Bind = IPAddress.Parse("10.0.0.1") };

        Assert.Empty(ConfigDiffEngine.Diff(previous, current, DefaultDepth));
    }

    [Fact]
    public void Diff_UserClassInNonSystemNamespace_StillRecurses()
    {
        var previous = new NestedPoolOptions { Pool = new PoolOptions { MaxSize = 10 } };
        var current = new NestedPoolOptions { Pool = new PoolOptions { MaxSize = 20 } };

        ConfigPropertyChange change = Assert.Single(ConfigDiffEngine.Diff(previous, current, DefaultDepth));

        Assert.Equal("Pool.MaxSize", change.Path);
        Assert.Equal(10, change.OldValue);
        Assert.Equal(20, change.NewValue);
    }
}
