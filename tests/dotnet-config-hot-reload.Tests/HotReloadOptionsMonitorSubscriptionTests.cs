using Microsoft.Extensions.Configuration;

namespace ConfigHotReload.Tests;

public class HotReloadOptionsMonitorSubscriptionTests
{
    private sealed class SubscriptionOptions
    {
        public string Name { get; set; } = string.Empty;
        public int Size { get; set; }
    }

    private static IConfigurationRoot CreateConfig() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Name"] = "alpha",
                ["Size"] = "1",
            })
            .Build();

    [Fact]
    public async Task Subscriber_ReceivesExactlyOneChangeSetPerRealReload_WithMatchingVersion()
    {
        var config = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<SubscriptionOptions>(config);
        var received = new List<ConfigChangeSet<SubscriptionOptions>>();
        using var subscription = monitor.OnChange(received.Add);

        config["Name"] = "beta";
        ConfigChangeSet<SubscriptionOptions>? first = await monitor.ReloadAsync();

        ConfigChangeSet<SubscriptionOptions> notified = Assert.Single(received);
        Assert.Same(first, notified);
        Assert.Equal(2, notified.Version);
        Assert.Equal(monitor.Version, notified.Version);

        // A reload without a diff is not a real reload and must not notify.
        await monitor.ReloadAsync();
        Assert.Single(received);

        config["Size"] = "2";
        ConfigChangeSet<SubscriptionOptions>? second = await monitor.ReloadAsync();

        Assert.Equal(2, received.Count);
        Assert.Same(second, received[1]);
        Assert.Equal(3, received[1].Version);
        Assert.Equal(monitor.Version, received[1].Version);
    }

    [Fact]
    public async Task TwoSubscribers_BothReceiveTheSameChangeSet()
    {
        var config = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<SubscriptionOptions>(config);
        var firstReceived = new List<ConfigChangeSet<SubscriptionOptions>>();
        var secondReceived = new List<ConfigChangeSet<SubscriptionOptions>>();
        using var first = monitor.OnChange(firstReceived.Add);
        using var second = monitor.OnChange(secondReceived.Add);

        config["Name"] = "beta";
        ConfigChangeSet<SubscriptionOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        Assert.Same(result, Assert.Single(firstReceived));
        Assert.Same(result, Assert.Single(secondReceived));
    }

    [Fact]
    public async Task DisposingSubscription_StopsFurtherCallbacks()
    {
        var config = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<SubscriptionOptions>(config);
        int calls = 0;
        IDisposable subscription = monitor.OnChange(_ => calls++);

        config["Name"] = "beta";
        await monitor.ReloadAsync();
        Assert.Equal(1, calls);

        subscription.Dispose();

        config["Name"] = "gamma";
        await monitor.ReloadAsync();
        Assert.Equal(1, calls);
    }

    [Fact]
    public void DisposingSubscriptionTwice_DoesNotThrow()
    {
        var config = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<SubscriptionOptions>(config);
        IDisposable subscription = monitor.OnChange(_ => { });

        subscription.Dispose();
        Exception? ex = Record.Exception(() => subscription.Dispose());

        Assert.Null(ex);
    }

    [Fact]
    public async Task SuppressNoOpReloads_FiresNothingForNoOpReload()
    {
        var config = CreateConfig();
        var settings = new HotReloadSettings { SuppressNoOpReloads = true };
        using var monitor = new HotReloadOptionsMonitor<SubscriptionOptions>(config, settings);
        int calls = 0;
        using var subscription = monitor.OnChange(_ => calls++);

        // Writing the same value again produces no diff.
        config["Name"] = "alpha";
        ConfigChangeSet<SubscriptionOptions>? result = await monitor.ReloadAsync();

        Assert.Null(result);
        Assert.Equal(0, calls);
        Assert.Equal(1, monitor.Version);
    }

    [Fact]
    public async Task ThrowingSubscriber_DoesNotPreventOtherSubscribersFromBeingCalled()
    {
        var config = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<SubscriptionOptions>(config);
        var received = new List<ConfigChangeSet<SubscriptionOptions>>();
        using var throwing = monitor.OnChange(_ => throw new InvalidOperationException("boom"));
        using var healthy = monitor.OnChange(received.Add);

        config["Name"] = "beta";
        AggregateException ex = await Assert.ThrowsAsync<AggregateException>(() => monitor.ReloadAsync());

        Assert.Single(ex.InnerExceptions);
        Assert.IsType<InvalidOperationException>(ex.InnerExceptions[0]);
        ConfigChangeSet<SubscriptionOptions> notified = Assert.Single(received);
        Assert.Equal(monitor.Version, notified.Version);
        Assert.Equal("beta", monitor.CurrentValue.Name);
    }

    [Fact]
    public void AfterDispose_OnChangeThrows_ButCurrentValueStillReadable()
    {
        var config = CreateConfig();
        var monitor = new HotReloadOptionsMonitor<SubscriptionOptions>(config);
        monitor.Dispose();

        Assert.Throws<ObjectDisposedException>(() => monitor.OnChange(_ => { }));
        Assert.Equal("alpha", monitor.CurrentValue.Name);
        Assert.Equal(1, monitor.Version);
    }

    [Fact]
    public void OnChange_NullCallback_ThrowsArgumentNullException()
    {
        var config = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<SubscriptionOptions>(config);

        Assert.Throws<ArgumentNullException>(() => monitor.OnChange(null!));
    }
}
