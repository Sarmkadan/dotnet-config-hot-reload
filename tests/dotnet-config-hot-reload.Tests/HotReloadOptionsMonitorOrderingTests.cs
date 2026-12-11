using Microsoft.Extensions.Configuration;

namespace ConfigHotReload.Tests;

public class HotReloadOptionsMonitorOrderingTests
{
    private sealed class OrderingOptions
    {
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>
    /// Provider whose values can be changed between reloads. <see cref="Set"/> swaps in a new dictionary, so a
    /// concurrent bind never reads a dictionary that is being mutated.
    /// </summary>
    private sealed class MutableProvider : ConfigurationProvider
    {
        private readonly object _writeLock = new();

        public void SetValue(string key, string value)
        {
            lock (_writeLock)
            {
                Data = new Dictionary<string, string?>(Data, StringComparer.OrdinalIgnoreCase) { [key] = value };
            }
        }
    }

    private sealed class MutableSource : IConfigurationSource
    {
        private readonly MutableProvider _provider;

        public MutableSource(MutableProvider provider) => _provider = provider;

        public IConfigurationProvider Build(IConfigurationBuilder builder) => _provider;
    }

    private static (MutableProvider Provider, IConfigurationRoot Config) CreateConfig()
    {
        var provider = new MutableProvider();
        provider.SetValue("Name", "initial");
        IConfigurationRoot config = new ConfigurationBuilder().Add(new MutableSource(provider)).Build();
        return (provider, config);
    }

    [Fact]
    public async Task ConcurrentReloads_DeliverChangeSetsInVersionOrder()
    {
        var (provider, config) = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<OrderingOptions>(config);
        var versions = new List<long>();
        using var subscription = monitor.OnChange(change =>
        {
            // Widens the race: odd versions are slow to deliver, so later commits queue up behind them.
            if (change.Version % 2 == 1)
            {
                Thread.SpinWait(200_000);
            }

            lock (versions)
            {
                versions.Add(change.Version);
            }
        });

        Task[] workers = Enumerable.Range(0, 8).Select(worker => Task.Run(async () =>
        {
            for (int i = 0; i < 50; i++)
            {
                provider.SetValue("Name", $"worker-{worker}-{i}");
                await monitor.ReloadAsync();
            }
        })).ToArray();

        await Task.WhenAll(workers);

        long[] delivered;
        lock (versions)
        {
            delivered = versions.ToArray();
        }

        Assert.NotEmpty(delivered);
        Assert.Equal(Enumerable.Range(2, delivered.Length).Select(v => (long)v), delivered);
        Assert.Equal(monitor.Version, delivered[^1]);
    }

    [Fact]
    public async Task ReentrantReload_IsDeliveredAfterCurrentChangeSetReachedAllSubscribers()
    {
        var (provider, config) = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<OrderingOptions>(config);
        var firstRecorded = new List<long>();
        var secondRecorded = new List<long>();
        bool nested = false;

        using var first = monitor.OnChange(change =>
        {
            firstRecorded.Add(change.Version);
            if (change.Version == 2 && !nested)
            {
                nested = true;
                provider.SetValue("Name", "nested");
                _ = monitor.ReloadAsync();
            }
        });
        using var second = monitor.OnChange(change => secondRecorded.Add(change.Version));

        provider.SetValue("Name", "outer");
        Task<ConfigChangeSet<OrderingOptions>?> reload = Task.Run(async () => await monitor.ReloadAsync());
        await reload.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(new long[] { 2, 3 }, firstRecorded);
        Assert.Equal(new long[] { 2, 3 }, secondRecorded);
        Assert.Equal(3, monitor.Version);
    }

    [Fact]
    public async Task ThrowingSubscriber_DoesNotBlockLaterVersions()
    {
        var (provider, config) = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<OrderingOptions>(config);
        var recorded = new List<long>();
        using var throwing = monitor.OnChange(change =>
        {
            if (change.Version == 2)
            {
                throw new InvalidOperationException("boom");
            }
        });
        using var healthy = monitor.OnChange(change => recorded.Add(change.Version));

        provider.SetValue("Name", "first");
        await Assert.ThrowsAsync<AggregateException>(() => monitor.ReloadAsync());

        provider.SetValue("Name", "second");
        ConfigChangeSet<OrderingOptions>? second = await monitor.ReloadAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotNull(second);
        Assert.Equal(3, second.Version);
        Assert.Equal(new long[] { 2, 3 }, recorded);
    }

    [Fact]
    public async Task ReentrantReload_ExceptionsFromNestedDelivery_SurfaceToOuterCaller()
    {
        var (provider, config) = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<OrderingOptions>(config);
        bool nested = false;

        using var nesting = monitor.OnChange(change =>
        {
            if (change.Version == 2 && !nested)
            {
                nested = true;
                provider.SetValue("Name", "nested");
                _ = monitor.ReloadAsync();
            }
        });
        using var throwingOnNested = monitor.OnChange(change =>
        {
            if (change.Version == 3)
            {
                throw new InvalidOperationException("nested boom");
            }
        });

        provider.SetValue("Name", "outer");
        AggregateException ex = await Assert.ThrowsAsync<AggregateException>(
            () => monitor.ReloadAsync().WaitAsync(TimeSpan.FromSeconds(5)));

        InvalidOperationException inner = Assert.IsType<InvalidOperationException>(Assert.Single(ex.InnerExceptions));
        Assert.Equal("nested boom", inner.Message);
        Assert.Equal(3, monitor.Version);
    }

    [Fact]
    public async Task Dispose_WhileAnotherThreadPublishes_DoesNotDeadlock()
    {
        var (provider, config) = CreateConfig();
        var monitor = new HotReloadOptionsMonitor<OrderingOptions>(config);
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);

        using var blocking = monitor.OnChange(change =>
        {
            if (change.Version == 2)
            {
                entered.Set();
                release.Wait(TimeSpan.FromSeconds(5));
            }
        });

        provider.SetValue("Name", "first");
        Task<ConfigChangeSet<OrderingOptions>?> publisher = Task.Run(async () => await monitor.ReloadAsync());
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)), "Subscriber for version 2 was not reached.");

        // Commit version 3 on another thread; it waits for version 2 to finish delivering.
        provider.SetValue("Name", "second");
        Task<ConfigChangeSet<OrderingOptions>?> waiting = Task.Run(async () => await monitor.ReloadAsync());
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (monitor.Version < 3 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.Equal(3, monitor.Version);

        Task disposing = Task.Run(monitor.Dispose);
        await disposing.WaitAsync(TimeSpan.FromSeconds(5));

        release.Set();
        await publisher.WaitAsync(TimeSpan.FromSeconds(5));
        await waiting.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
