using Microsoft.Extensions.Configuration;

namespace ConfigHotReload.Tests;

public class HotReloadOptionsMonitorReloadTests
{
    private sealed class AppOptions
    {
        public string Name { get; set; } = string.Empty;
        public int Size { get; set; }
        public string Secret { get; set; } = string.Empty;
    }

    private sealed class RejectingValidator : IConfigValidator<AppOptions>
    {
        public ConfigValidationResult Validate(AppOptions candidate, AppOptions? current) =>
            candidate.Size < 0
                ? ConfigValidationResult.Fail("Size must be non-negative.", "Size is negative.")
                : ConfigValidationResult.Success;
    }

    /// <summary>Provider that re-reads its backing dictionary on every load, so <see cref="MutableConfig.Set"/> is visible after a reload.</summary>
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

    /// <summary>Configuration whose values can be changed between reloads.</summary>
    private sealed class MutableConfig
    {
        private readonly Dictionary<string, string?> _values = new()
        {
            ["Name"] = "alpha",
            ["Size"] = "1",
            ["Secret"] = "s1",
        };

        private readonly MutableProvider _provider;

        public MutableConfig()
        {
            _provider = new MutableProvider(_values);
            Root = new ConfigurationBuilder().Add(new MutableSource(_provider)).Build();
        }

        public IConfigurationRoot Root { get; }

        public void Set(string key, string? value)
        {
            _values[key] = value;
            _provider.Load();
            _provider.Raise();
        }
    }

    private static HotReloadOptionsMonitor<AppOptions> Create(
        MutableConfig config,
        HotReloadSettings? settings = null,
        IConfigValidator<AppOptions>? validator = null) =>
        new(config.Root, settings, validator);

    [Fact]
    public async Task Reload_WithChange_BumpsVersionSwapsValueAndNotifies()
    {
        var config = new MutableConfig();
        using var monitor = Create(config);
        ConfigChangeSet<AppOptions>? notified = null;
        using var subscription = monitor.OnChange(change => notified = change);

        config.Set("Name", "beta");
        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        Assert.Same(result, notified);
        Assert.Equal(2, monitor.Version);
        Assert.Equal(2, result!.Version);
        Assert.Equal("beta", monitor.CurrentValue.Name);
        Assert.Equal("alpha", result.Previous.Name);
        Assert.Equal("beta", result.Current.Name);
        ConfigPropertyChange change = Assert.Single(result.Changes);
        Assert.Equal("Name", change.Path);
        Assert.Equal("alpha", change.OldValue);
        Assert.Equal("beta", change.NewValue);
    }

    [Fact]
    public async Task Reload_WithoutChange_ReturnsNullAndKeepsVersion()
    {
        var config = new MutableConfig();
        using var monitor = Create(config);
        int notifications = 0;
        using var subscription = monitor.OnChange(_ => notifications++);

        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.Null(result);
        Assert.Equal(1, monitor.Version);
        Assert.Equal(0, notifications);
    }

    [Fact]
    public async Task Reload_NoOpWithSuppressDisabled_BumpsVersionAndNotifiesWithEmptyChanges()
    {
        var config = new MutableConfig();
        var settings = new HotReloadSettings { SuppressNoOpReloads = false };
        using var monitor = Create(config, settings);
        ConfigChangeSet<AppOptions>? notified = null;
        using var subscription = monitor.OnChange(change => notified = change);

        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        Assert.Empty(result!.Changes);
        Assert.Equal(2, monitor.Version);
        Assert.Same(result, notified);
    }

    [Fact]
    public async Task Reload_ValidationFailure_KeepsLastGoodWhenConfigured()
    {
        var config = new MutableConfig();
        using var monitor = Create(config, validator: new RejectingValidator());

        config.Set("Size", "-5");
        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.Null(result);
        Assert.Equal(1, monitor.Version);
        Assert.Equal(1, monitor.CurrentValue.Size);
    }

    [Fact]
    public async Task Reload_ValidationFailure_ThrowsWithErrorsWhenNotKeepingLastGood()
    {
        var config = new MutableConfig();
        var settings = new HotReloadSettings { KeepLastGoodOnValidationFailure = false };
        using var monitor = Create(config, settings, new RejectingValidator());

        config.Set("Size", "-5");
        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => monitor.ReloadAsync());

        Assert.Contains("Size must be non-negative.", ex.Message);
        Assert.Contains("Size is negative.", ex.Message);
        Assert.Equal(1, monitor.Version);
    }

    [Fact]
    public async Task Reload_MasksSensitivePathsInChanges()
    {
        var config = new MutableConfig();
        var settings = new HotReloadSettings();
        settings.SensitivePaths.Add("Secret");
        using var monitor = Create(config, settings);

        config.Set("Secret", "s2");
        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        ConfigPropertyChange change = Assert.Single(result!.Changes);
        Assert.Equal("Secret", change.Path);
        Assert.Equal(SensitiveValueMasker.Mask, change.OldValue);
        Assert.Equal(SensitiveValueMasker.Mask, change.NewValue);
    }

    [Fact]
    public async Task Reload_CancelledToken_ThrowsBeforeBinding()
    {
        var config = new MutableConfig();
        using var monitor = Create(config);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => monitor.ReloadAsync(cts.Token));
        Assert.Equal(1, monitor.Version);
    }

    [Fact]
    public async Task Reload_AfterDispose_ThrowsObjectDisposedException()
    {
        var config = new MutableConfig();
        var monitor = Create(config);
        monitor.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => monitor.ReloadAsync());
    }

    [Fact]
    public async Task ReloadToken_FiresDebouncedReload()
    {
        var config = new MutableConfig();
        var settings = new HotReloadSettings { Debounce = TimeSpan.FromMilliseconds(10) };
        using var monitor = Create(config, settings);

        config.Set("Name", "beta");
        await monitor.WaitForPendingReloadAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, monitor.Version);
        Assert.Equal("beta", monitor.CurrentValue.Name);
    }

    [Fact]
    public async Task ReloadToken_DebouncedValidationFailure_RaisesReloadFailedWithoutThrowing()
    {
        var config = new MutableConfig();
        var settings = new HotReloadSettings
        {
            Debounce = TimeSpan.FromMilliseconds(10),
            KeepLastGoodOnValidationFailure = false,
        };
        using var monitor = Create(config, settings, new RejectingValidator());
        Exception? failure = null;
        monitor.ReloadFailed += (_, ex) => failure = ex;

        config.Set("Size", "-5");
        await monitor.WaitForPendingReloadAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal(1, monitor.Version);
        Assert.Equal(1, monitor.CurrentValue.Size);
    }

    [Fact]
    public async Task ReloadAsync_BypassesDebounce()
    {
        var config = new MutableConfig();
        var settings = new HotReloadSettings { Debounce = TimeSpan.FromMinutes(5) };
        using var monitor = Create(config, settings);

        config.Set("Name", "beta");
        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        Assert.Equal(2, monitor.Version);
        Assert.Equal("beta", monitor.CurrentValue.Name);
    }

    [Fact]
    public async Task WaitForPendingReload_CompletesImmediatelyWhenNothingIsPending()
    {
        using var monitor = Create(new MutableConfig());

        await monitor.WaitForPendingReloadAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Dispose_IsIdempotent()
    {
        var monitor = Create(new MutableConfig());

        monitor.Dispose();
        monitor.Dispose();
    }

    [Fact]
    public void OnChange_AfterDispose_ThrowsObjectDisposedException()
    {
        var monitor = Create(new MutableConfig());
        monitor.Dispose();

        Assert.Throws<ObjectDisposedException>(() => monitor.OnChange(_ => { }));
    }

    [Fact]
    public async Task Dispose_KeepsLastSnapshotReadable()
    {
        var config = new MutableConfig();
        var monitor = Create(config);
        config.Set("Name", "beta");
        await monitor.ReloadAsync();

        monitor.Dispose();

        Assert.Equal(2, monitor.Version);
        Assert.Equal("beta", monitor.CurrentValue.Name);
        Assert.NotEqual(default, monitor.LastReloadedAt);
    }

    [Fact]
    public void SubscriptionDisposedAfterMonitorDispose_DoesNotThrow()
    {
        var monitor = Create(new MutableConfig());
        IDisposable subscription = monitor.OnChange(_ => { });

        monitor.Dispose();
        var ex = Record.Exception(() => subscription.Dispose());

        Assert.Null(ex);
    }

    [Fact]
    public async Task Dispose_ReleasesSubscribers_SoTheyAreNotNotified()
    {
        var config = new MutableConfig();
        var monitor = Create(config);
        int calls = 0;
        using IDisposable subscription = monitor.OnChange(_ => calls++);

        monitor.Dispose();

        // Reload can't run after Dispose, so the callback must not fire through any path.
        Assert.Equal(0, calls);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => monitor.ReloadAsync());
        Assert.Equal(0, calls);
    }
}

public class HotReloadOptionsMonitorInMemoryReloadTests
{
    private sealed class DatabaseOptions
    {
        public int Timeout { get; set; }
        public string Host { get; set; } = string.Empty;
    }

    private static IConfigurationRoot CreateConfig() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Timeout"] = "30",
                ["Database:Host"] = "db.local",
            })
            .Build();

    private static HotReloadOptionsMonitor<DatabaseOptions> Create(
        IConfigurationRoot config,
        HotReloadSettings? settings = null) =>
        new(config.GetSection("Database"), settings);

    [Fact]
    public void InitialState_VersionIsOneAndCurrentValueIsBound()
    {
        using var monitor = Create(CreateConfig());

        Assert.Equal(1, monitor.Version);
        Assert.Equal(30, monitor.CurrentValue.Timeout);
        Assert.Equal("db.local", monitor.CurrentValue.Host);
    }

    [Fact]
    public async Task ChangedTimeout_ReturnsChangeSetWithTimeoutDiffAndBumpsVersion()
    {
        IConfigurationRoot config = CreateConfig();
        using var monitor = Create(config);

        config["Database:Timeout"] = "60";
        ConfigChangeSet<DatabaseOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        ConfigPropertyChange change = Assert.Single(result!.Changes);
        Assert.Equal("Timeout", change.Path);
        Assert.Equal(30, change.OldValue);
        Assert.Equal(60, change.NewValue);
        Assert.Equal(2, result.Version);
        Assert.Equal(2, monitor.Version);
        Assert.Equal(60, monitor.CurrentValue.Timeout);
        Assert.Equal(30, result.Previous.Timeout);
        Assert.Equal(60, result.Current.Timeout);
    }

    [Fact]
    public async Task ReloadWithoutChanges_WhenSuppressed_ReturnsNullAndKeepsVersion()
    {
        IConfigurationRoot config = CreateConfig();
        var settings = new HotReloadSettings { SuppressNoOpReloads = true };
        using var monitor = Create(config, settings);

        ConfigChangeSet<DatabaseOptions>? result = await monitor.ReloadAsync();

        Assert.Null(result);
        Assert.Equal(1, monitor.Version);
    }

    [Fact]
    public async Task ReloadWithoutChanges_WhenNotSuppressed_ReturnsEmptyChangesAndBumpsVersion()
    {
        IConfigurationRoot config = CreateConfig();
        var settings = new HotReloadSettings { SuppressNoOpReloads = false };
        using var monitor = Create(config, settings);

        ConfigChangeSet<DatabaseOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        Assert.Empty(result!.Changes);
        Assert.Equal(2, result.Version);
        Assert.Equal(2, monitor.Version);
    }

    [Fact]
    public async Task LastReloadedAt_AdvancesAfterRealReload()
    {
        IConfigurationRoot config = CreateConfig();
        using var monitor = Create(config);
        DateTimeOffset before = monitor.LastReloadedAt;
        await Task.Delay(20);

        config["Database:Timeout"] = "60";
        ConfigChangeSet<DatabaseOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        Assert.True(monitor.LastReloadedAt > before);
        Assert.Equal(result!.Timestamp, monitor.LastReloadedAt);
    }

    [Fact]
    public async Task ChangeSet_PreviousAndCurrentAreDistinctInstances()
    {
        IConfigurationRoot config = CreateConfig();
        using var monitor = Create(config);
        DatabaseOptions initial = monitor.CurrentValue;

        config["Database:Timeout"] = "60";
        ConfigChangeSet<DatabaseOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        Assert.Same(initial, result!.Previous);
        Assert.Same(monitor.CurrentValue, result.Current);
        Assert.NotSame(result.Previous, result.Current);
    }
}
