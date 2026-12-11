using Microsoft.Extensions.Configuration;

namespace ConfigHotReload.Tests;

public class HotReloadOptionsMonitorBindingTests
{
    private sealed class AppOptions
    {
        public string Name { get; set; } = "default-name";
        public int Size { get; set; } = 7;
        public List<string> Tags { get; set; } = new();
    }

    /// <summary>Provider that re-reads its backing dictionary on every load, so changes are visible after a reload.</summary>
    private sealed class MutableProvider : ConfigurationProvider
    {
        private readonly Dictionary<string, string?> _backing;

        public MutableProvider(Dictionary<string, string?> backing) => _backing = backing;

        public override void Load()
        {
            Data = new Dictionary<string, string?>(_backing, StringComparer.OrdinalIgnoreCase);
        }

        public void Raise() => OnReload();
    }

    private sealed class MutableSource : IConfigurationSource
    {
        public MutableSource(MutableProvider provider) => Provider = provider;

        public MutableProvider Provider { get; }

        public IConfigurationProvider Build(IConfigurationBuilder builder) => Provider;
    }

    /// <summary>Configuration whose values can be set, removed or cleared between reloads.</summary>
    private sealed class MutableConfig
    {
        private readonly Dictionary<string, string?> _values;
        private readonly MutableProvider _provider;

        public MutableConfig(Dictionary<string, string?>? initial = null)
        {
            _values = new Dictionary<string, string?>(
                initial ?? new Dictionary<string, string?> { ["App:Name"] = "alpha", ["App:Size"] = "1" },
                StringComparer.OrdinalIgnoreCase);
            _provider = new MutableProvider(_values);
            Root = new ConfigurationBuilder().Add(new MutableSource(_provider)).Build();
        }

        public IConfigurationRoot Root { get; }

        public void Set(string key, string? value)
        {
            _values[key] = value;
            Reload();
        }

        public void Remove(string key)
        {
            _values.Remove(key);
            Reload();
        }

        public void Clear()
        {
            _values.Clear();
            Reload();
        }

        private void Reload()
        {
            _provider.Load();
            _provider.Raise();
        }
    }

    private static HotReloadOptionsMonitor<AppOptions> Create(
        MutableConfig config,
        HotReloadSettings? settings = null) =>
        new(config.Root.GetSection("App"), settings);

    [Fact]
    public void Constructor_MissingSection_UsesOptionsDefaults()
    {
        var config = new MutableConfig(new Dictionary<string, string?>());
        using var monitor = Create(config);

        Assert.Equal("default-name", monitor.CurrentValue.Name);
        Assert.Equal(7, monitor.CurrentValue.Size);
        Assert.Equal(1, monitor.Version);
    }

    [Fact]
    public void Constructor_UnconvertibleValue_ThrowsInvalidOperationException()
    {
        var config = new MutableConfig(new Dictionary<string, string?> { ["App:Size"] = "abc" });

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => Create(config));

        Assert.Contains("App:Size", ex.Message);
    }

    [Fact]
    public async Task Reload_UnconvertibleValue_ThrowsAndKeepsSnapshot()
    {
        var config = new MutableConfig();
        using var monitor = Create(config);
        AppOptions before = monitor.CurrentValue;

        config.Set("App:Size", "abc");
        await Assert.ThrowsAsync<InvalidOperationException>(() => monitor.ReloadAsync());

        Assert.Equal(1, monitor.CurrentValue.Size);
        Assert.Equal(1, monitor.Version);
        Assert.Same(before, monitor.CurrentValue);
    }

    [Fact]
    public async Task Reload_AfterBindFailure_RecoversOnNextValidValue()
    {
        var config = new MutableConfig();
        using var monitor = Create(config);

        config.Set("App:Size", "abc");
        await Assert.ThrowsAsync<InvalidOperationException>(() => monitor.ReloadAsync());

        config.Set("App:Size", "5");
        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        Assert.Equal(2, monitor.Version);
        Assert.Equal(5, monitor.CurrentValue.Size);
    }

    [Fact]
    public async Task DebouncedReload_UnconvertibleValue_RaisesReloadFailed()
    {
        var config = new MutableConfig();
        var settings = new HotReloadSettings { Debounce = TimeSpan.FromMilliseconds(10) };
        using var monitor = Create(config, settings);
        Exception? failure = null;
        monitor.ReloadFailed += (_, ex) => failure = ex;
        AppOptions before = monitor.CurrentValue;

        config.Set("App:Size", "abc");
        await monitor.WaitForPendingReloadAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal(1, monitor.Version);
        Assert.Same(before, monitor.CurrentValue);

        config.Set("App:Size", "9");
        await monitor.WaitForPendingReloadAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, monitor.Version);
        Assert.Equal(9, monitor.CurrentValue.Size);
    }

    [Fact]
    public async Task Reload_KeyRemoved_RevertsPropertyToClassDefault()
    {
        var config = new MutableConfig();
        using var monitor = Create(config);
        ConfigChangeSet<AppOptions>? notified = null;
        using IDisposable subscription = monitor.OnChange(change => notified = change);

        config.Remove("App:Name");
        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        Assert.Same(result, notified);
        Assert.Equal("default-name", monitor.CurrentValue.Name);
        ConfigPropertyChange change = Assert.Single(result!.Changes);
        Assert.Equal("Name", change.Path);
        Assert.Equal("alpha", change.OldValue);
        Assert.Equal("default-name", change.NewValue);
    }

    [Fact]
    public async Task Reload_WholeSectionRemoved_RevertsEverythingToDefaults()
    {
        var config = new MutableConfig();
        using var monitor = Create(config);

        config.Clear();
        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        Assert.Equal(2, result!.Version);
        Assert.Equal("default-name", monitor.CurrentValue.Name);
        Assert.Equal(7, monitor.CurrentValue.Size);
        Assert.Equal(2, result.Changes.Count);
        Assert.Contains(result.Changes, c => c.Path == "Name" && (string?)c.OldValue == "alpha" && (string?)c.NewValue == "default-name");
        Assert.Contains(result.Changes, c => c.Path == "Size" && (int?)c.OldValue == 1 && (int?)c.NewValue == 7);
    }

    [Fact]
    public async Task Reload_ListElementAppended_ReportsIndexedPath()
    {
        var config = new MutableConfig(new Dictionary<string, string?> { ["App:Tags:0"] = "a" });
        using var monitor = Create(config);

        config.Set("App:Tags:1", "b");
        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        ConfigPropertyChange change = Assert.Single(result!.Changes);
        Assert.Equal("Tags[1]", change.Path);
        Assert.Null(change.OldValue);
        Assert.Equal("b", change.NewValue);
        Assert.Equal(new[] { "a", "b" }, monitor.CurrentValue.Tags);
    }

    [Fact]
    public async Task Reload_UnknownKeyAdded_IsIgnoredAsNoOp()
    {
        var config = new MutableConfig();
        using var monitor = Create(config);

        config.Set("App:Typo", "x");
        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.Null(result);
        Assert.Equal(1, monitor.Version);
    }

    [Fact]
    public void Constructor_KeysDifferingOnlyInCase_Bind()
    {
        var config = new MutableConfig(new Dictionary<string, string?>
        {
            ["app:name"] = "zeta",
            ["APP:size"] = "9",
        });
        using var monitor = Create(config);

        Assert.Equal("zeta", monitor.CurrentValue.Name);
        Assert.Equal(9, monitor.CurrentValue.Size);
    }
}
