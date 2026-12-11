using System.Diagnostics;
using Microsoft.Extensions.Configuration;

namespace ConfigHotReload.Tests;

[Trait("Category", "Integration")]
public sealed class JsonFileReloadIntegrationTests : IDisposable
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(20);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "chr-tests-" + Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _subscriptions = new();

    private IConfigurationRoot? _root;
    private HotReloadOptionsMonitor<DatabaseOptions>? _monitor;

    static JsonFileReloadIntegrationTests()
    {
        // Polling avoids depending on inotify behaviour in Linux containers and on network file systems.
        Environment.SetEnvironmentVariable("DOTNET_USE_POLLING_FILE_WATCHER", "1");
    }

    public JsonFileReloadIntegrationTests()
    {
        Directory.CreateDirectory(_dir);
    }

    private sealed class DatabaseOptions
    {
        public string ConnectionString { get; set; } = string.Empty;

        public PoolOptions Pool { get; set; } = new();
    }

    private sealed class PoolOptions
    {
        public int MaxSize { get; set; }
    }

    private sealed class MinimumPoolSizeValidator : IConfigValidator<DatabaseOptions>
    {
        public ConfigValidationResult Validate(DatabaseOptions candidate, DatabaseOptions? current) =>
            candidate.Pool.MaxSize >= 1
                ? ConfigValidationResult.Success
                : ConfigValidationResult.Fail("Pool.MaxSize must be at least 1.");
    }

    private string FilePath => Path.Combine(_dir, "appsettings.json");

    public void Dispose()
    {
        _monitor?.Dispose();

        foreach (IDisposable subscription in _subscriptions)
        {
            subscription.Dispose();
        }

        if (_root is IDisposable root)
        {
            root.Dispose();
        }

        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // A watcher or antivirus scanner may still hold a handle; the temp directory is disposable.
        }
    }

    /// <summary>Writes the file atomically: content goes to a temp file in the same directory, which then replaces the target.</summary>
    private void WriteFile(string content)
    {
        string temp = Path.Combine(_dir, "appsettings." + Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllText(temp, content);
        File.Move(temp, FilePath, overwrite: true);
    }

    private static string Json(string connectionString, int maxSize) =>
        $$"""
        {
          "Database": {
            "ConnectionString": "{{connectionString}}",
            "Pool": { "MaxSize": {{maxSize}} }
          }
        }
        """;

    private void StartMonitor(string initialJson, HotReloadSettings? settings = null, IConfigValidator<DatabaseOptions>? validator = null)
    {
        WriteFile(initialJson);

        _root = new ConfigurationBuilder()
            .SetBasePath(_dir)
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
            .Build();

        settings ??= new HotReloadSettings { Debounce = TimeSpan.FromMilliseconds(100) };
        _monitor = new HotReloadOptionsMonitor<DatabaseOptions>(_root.GetSection("Database"), settings, validator);
    }

    /// <summary>Subscribes before the caller writes, so a change set cannot be missed. Returns the first change set matching the predicate.</summary>
    private Task<ConfigChangeSet<DatabaseOptions>> ExpectChangeAsync(Func<ConfigChangeSet<DatabaseOptions>, bool> predicate)
    {
        var tcs = new TaskCompletionSource<ConfigChangeSet<DatabaseOptions>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _subscriptions.Add(_monitor!.OnChange(change =>
        {
            if (predicate(change))
            {
                tcs.TrySetResult(change);
            }
        }));

        return tcs.Task.WaitAsync(WaitTimeout);
    }

    /// <summary>
    /// Completes when the configuration root has re-read the file (the reload token fires after the provider loads),
    /// which is the earliest point at which the monitor can have seen the write. Used instead of a fixed delay so that
    /// a negative assertion never passes merely because the watcher has not polled yet.
    /// </summary>
    private Task ExpectFileReloadedAsync()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _root!.GetReloadToken().RegisterChangeCallback(_ => tcs.TrySetResult(), state: null);
        return tcs.Task.WaitAsync(WaitTimeout);
    }

    [Fact]
    public async Task FileEdit_PropagatesToCurrentValueAndSubscribers()
    {
        StartMonitor(Json("Server=a", 10));

        Task<ConfigChangeSet<DatabaseOptions>> changed = ExpectChangeAsync(change => change.Version == 2);

        WriteFile(Json("Server=a", 20));

        ConfigChangeSet<DatabaseOptions> change = await changed;

        Assert.Equal(2, change.Version);
        ConfigPropertyChange property = Assert.Single(change.Changes);
        Assert.Equal("Pool.MaxSize", property.Path);
        Assert.Equal(10, property.OldValue);
        Assert.Equal(20, property.NewValue);
        Assert.Equal(20, _monitor!.CurrentValue.Pool.MaxSize);
    }

    [Fact]
    public async Task BurstOfWrites_WithinDebounce_ProducesSingleChangeSetWithFinalValue()
    {
        StartMonitor(Json("Server=a", 10));

        var changeSets = new List<ConfigChangeSet<DatabaseOptions>>();
        var finalSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _subscriptions.Add(_monitor!.OnChange(change =>
        {
            changeSets.Add(change);
            if (change.Current.Pool.MaxSize == 25)
            {
                finalSeen.TrySetResult();
            }
        }));

        // Five writes 10 ms apart, as an editor's multi-write save would produce.
        int[] values = { 11, 15, 19, 22, 25 };
        foreach (int value in values)
        {
            WriteFile(Json("Server=a", value));
            await Task.Delay(10);
        }

        // Wait for the final value to be delivered before asking the scheduler to go idle.
        await finalSeen.Task.WaitAsync(WaitTimeout);
        await _monitor.WaitForPendingReloadAsync().WaitAsync(WaitTimeout);

        Assert.Equal(25, _monitor.CurrentValue.Pool.MaxSize);
        Assert.Equal(1, changeSets.Count(change => change.Current.Pool.MaxSize == 25));
        Assert.InRange(changeSets.Count, 1, 2);
    }

    [Fact]
    public async Task InvalidJsonWrite_KeepsLastGoodSnapshot()
    {
        StartMonitor(Json("Server=a", 10));

        WriteFile("{ \"Database\": { \"Pool\": { \"MaxSize\": ");

        // Observed behaviour: the JSON provider throws a parse error while loading, so it never raises the reload token.
        // The monitor is not notified at all, and there is no signal to wait on. The truncated file is therefore
        // observed for a bounded period, and the snapshot must not move during it.
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromMilliseconds(1500))
        {
            Assert.Equal(1, _monitor!.Version);
            await Task.Delay(20);
        }

        Assert.Equal(10, _monitor!.CurrentValue.Pool.MaxSize);

        Task<ConfigChangeSet<DatabaseOptions>> recovered = ExpectChangeAsync(change => change.Version == 2);

        WriteFile(Json("Server=a", 30));

        ConfigChangeSet<DatabaseOptions> change = await recovered;
        Assert.Equal(10, change.Previous.Pool.MaxSize);
        Assert.Equal(30, change.Current.Pool.MaxSize);
        Assert.Equal(2, _monitor.Version);
    }

    [Fact]
    public async Task ValidatorRejectsFileEdit_SnapshotUnchanged_ThenAcceptsFix()
    {
        StartMonitor(Json("Server=a", 10), validator: new MinimumPoolSizeValidator());

        Task reloaded = ExpectFileReloadedAsync();

        WriteFile(Json("Server=a", 0));

        await reloaded;
        await _monitor!.WaitForPendingReloadAsync().WaitAsync(WaitTimeout);
        Assert.Equal(1, _monitor.Version);
        Assert.Equal(10, _monitor.CurrentValue.Pool.MaxSize);

        Task<ConfigChangeSet<DatabaseOptions>> accepted = ExpectChangeAsync(change => change.Version == 2);

        WriteFile(Json("Server=a", 5));

        ConfigChangeSet<DatabaseOptions> change = await accepted;
        ConfigPropertyChange property = Assert.Single(change.Changes);
        Assert.Equal("Pool.MaxSize", property.Path);
        Assert.Equal(10, property.OldValue);
        Assert.Equal(5, property.NewValue);
    }

    [Fact]
    public async Task SensitivePathFromFile_IsMaskedInNotification()
    {
        var settings = new HotReloadSettings { Debounce = TimeSpan.FromMilliseconds(100) };
        settings.SensitivePaths.Add("ConnectionString");
        StartMonitor(Json("Server=old;Password=one", 10), settings);

        Task<ConfigChangeSet<DatabaseOptions>> changed = ExpectChangeAsync(change => change.Version == 2);

        WriteFile(Json("Server=new;Password=two", 10));

        ConfigChangeSet<DatabaseOptions> change = await changed;
        ConfigPropertyChange property = Assert.Single(change.Changes);
        Assert.Equal("ConnectionString", property.Path);
        Assert.Equal("***", property.OldValue);
        Assert.Equal("***", property.NewValue);
        Assert.Equal("Server=new;Password=two", change.Current.ConnectionString);
    }

    [Fact]
    public async Task Dispose_StopsReactingToFileEdits()
    {
        StartMonitor(Json("Server=a", 10));

        _monitor!.Dispose();

        Task reloaded = ExpectFileReloadedAsync();

        WriteFile(Json("Server=a", 99));

        // The root still reloads, so the file has been re-read; the disposed monitor must not react to it.
        await reloaded;
        Assert.Equal(1, _monitor.Version);
        Assert.Equal(10, _monitor.CurrentValue.Pool.MaxSize);
    }
}
