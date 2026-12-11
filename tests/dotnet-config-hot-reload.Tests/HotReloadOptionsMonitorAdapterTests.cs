using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace ConfigHotReload.Tests;

public class HotReloadOptionsMonitorAdapterTests
{
    private sealed class AppOptions
    {
        public string Name { get; set; } = string.Empty;
        public int Size { get; set; }
    }

    /// <summary>Hand-written <see cref="IHotReloadOptions{TOptions}"/> that records forwarding and lets tests raise changes directly.</summary>
    private sealed class FakeHotReloadOptions : IHotReloadOptions<AppOptions>
    {
        private readonly List<Action<ConfigChangeSet<AppOptions>>> _callbacks = new();

        public FakeHotReloadOptions(AppOptions initial) => CurrentValue = initial;

        public AppOptions CurrentValue { get; set; }

        public long Version => 1;

        public DateTimeOffset LastReloadedAt => DateTimeOffset.UnixEpoch;

        public int OnChangeCalls { get; private set; }

        public int Disposals { get; private set; }

        public int RegisteredCallbacks => _callbacks.Count;

        public IDisposable OnChange(Action<ConfigChangeSet<AppOptions>> onChange)
        {
            OnChangeCalls++;
            _callbacks.Add(onChange);
            return new Handle(this, onChange);
        }

        public Task<ConfigChangeSet<AppOptions>?> ReloadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<ConfigChangeSet<AppOptions>?>(null);

        public void Raise(ConfigChangeSet<AppOptions> change)
        {
            foreach (Action<ConfigChangeSet<AppOptions>> callback in _callbacks.ToArray())
            {
                callback(change);
            }
        }

        private void Remove(Action<ConfigChangeSet<AppOptions>> callback)
        {
            _callbacks.Remove(callback);
            Disposals++;
        }

        private sealed class Handle : IDisposable
        {
            private readonly FakeHotReloadOptions _owner;
            private readonly Action<ConfigChangeSet<AppOptions>> _callback;
            private bool _disposed;

            public Handle(FakeHotReloadOptions owner, Action<ConfigChangeSet<AppOptions>> callback)
            {
                _owner = owner;
                _callback = callback;
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _owner.Remove(_callback);
            }
        }
    }

    /// <summary>Provider whose values can be changed at runtime; <see cref="Set"/> raises a reload token like a file watcher would.</summary>
    private sealed class MutableProvider : ConfigurationProvider
    {
        public override void Set(string key, string? value)
        {
            base.Set(key, value);
            OnReload();
        }
    }

    private sealed class MutableSource : IConfigurationSource
    {
        public MutableSource(MutableProvider provider) => Provider = provider;

        public MutableProvider Provider { get; }

        public IConfigurationProvider Build(IConfigurationBuilder builder) => Provider;
    }

    private static ConfigChangeSet<AppOptions> CreateChange(AppOptions previous, AppOptions current) =>
        new(previous, current, 2, Array.Empty<ConfigPropertyChange>(), DateTimeOffset.UtcNow);

    [Fact]
    public void Constructor_NullInner_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new HotReloadOptionsMonitorAdapter<AppOptions>(null!));
    }

    [Fact]
    public void CurrentValue_ForwardsToInner_AndTracksLaterSwaps()
    {
        var first = new AppOptions { Name = "alpha", Size = 1 };
        var fake = new FakeHotReloadOptions(first);
        var adapter = new HotReloadOptionsMonitorAdapter<AppOptions>(fake);

        Assert.Same(first, adapter.CurrentValue);

        var second = new AppOptions { Name = "beta", Size = 2 };
        fake.CurrentValue = second;

        Assert.Same(second, adapter.CurrentValue);
    }

    public static TheoryData<string?> DefaultNames => new() { null, Options.DefaultName };

    [Theory]
    [MemberData(nameof(DefaultNames))]
    public void Get_DefaultNames_ReturnCurrentValue(string? name)
    {
        var current = new AppOptions { Name = "alpha" };
        var fake = new FakeHotReloadOptions(current);
        var adapter = new HotReloadOptionsMonitorAdapter<AppOptions>(fake);

        AppOptions result = adapter.Get(name);

        Assert.Same(current, result);
    }

    [Fact]
    public void Get_NamedOptions_ThrowsNotSupportedWithRequestedName()
    {
        var fake = new FakeHotReloadOptions(new AppOptions());
        var adapter = new HotReloadOptionsMonitorAdapter<AppOptions>(fake);

        NotSupportedException exception = Assert.Throws<NotSupportedException>(() => adapter.Get("tenantA"));

        Assert.Contains("'tenantA'", exception.Message);
    }

    [Fact]
    public void OnChange_NullListener_Throws()
    {
        var fake = new FakeHotReloadOptions(new AppOptions());
        var adapter = new HotReloadOptionsMonitorAdapter<AppOptions>(fake);

        Assert.Throws<ArgumentNullException>(() => adapter.OnChange(null!));
        Assert.Equal(0, fake.OnChangeCalls);
    }

    [Fact]
    public void OnChange_ListenerReceivesCurrentInstanceAndDefaultName()
    {
        var fake = new FakeHotReloadOptions(new AppOptions());
        var adapter = new HotReloadOptionsMonitorAdapter<AppOptions>(fake);
        AppOptions? receivedOptions = null;
        string? receivedName = null;
        using IDisposable subscription = adapter.OnChange((options, name) =>
        {
            receivedOptions = options;
            receivedName = name;
        });

        var previous = new AppOptions { Name = "alpha" };
        var current = new AppOptions { Name = "beta" };
        fake.Raise(CreateChange(previous, current));

        Assert.Same(current, receivedOptions);
        Assert.Equal(Options.DefaultName, receivedName);
    }

    [Fact]
    public void OnChange_DisposingReturnedHandle_UnsubscribesFromInner()
    {
        var fake = new FakeHotReloadOptions(new AppOptions());
        var adapter = new HotReloadOptionsMonitorAdapter<AppOptions>(fake);
        int calls = 0;
        IDisposable subscription = adapter.OnChange((_, _) => calls++);

        subscription.Dispose();
        fake.Raise(CreateChange(new AppOptions(), new AppOptions { Name = "beta" }));

        Assert.Equal(1, fake.Disposals);
        Assert.Equal(0, fake.RegisteredCallbacks);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task OnChange_WithRealMonitor_FiresOncePerRealReloadAndNotOnNoOp()
    {
        var provider = new MutableProvider();
        provider.Set("Name", "alpha");
        IConfigurationRoot root = new ConfigurationBuilder().Add(new MutableSource(provider)).Build();
        using var monitor = new HotReloadOptionsMonitor<AppOptions>(
            root,
            new HotReloadSettings { Debounce = TimeSpan.FromMinutes(1) });
        var adapter = new HotReloadOptionsMonitorAdapter<AppOptions>(monitor);
        var received = new List<(string Name, string? OptionsName)>();
        using IDisposable subscription = adapter.OnChange((options, name) => received.Add((options.Name, name)));

        provider.Set("Name", "beta");
        await monitor.ReloadAsync();

        (string Name, string? OptionsName) notification = Assert.Single(received);
        Assert.Equal("beta", notification.Name);
        Assert.Equal(Options.DefaultName, notification.OptionsName);

        await monitor.ReloadAsync();

        Assert.Single(received);
        Assert.Equal("beta", adapter.CurrentValue.Name);
    }

    [Fact]
    public void OnChange_TwoListeners_BothInvoked()
    {
        var fake = new FakeHotReloadOptions(new AppOptions());
        var adapter = new HotReloadOptionsMonitorAdapter<AppOptions>(fake);
        int first = 0;
        int second = 0;
        using IDisposable firstSubscription = adapter.OnChange((_, _) => first++);
        using IDisposable secondSubscription = adapter.OnChange((_, _) => second++);

        fake.Raise(CreateChange(new AppOptions(), new AppOptions { Name = "beta" }));

        Assert.Equal(1, first);
        Assert.Equal(1, second);
    }
}
