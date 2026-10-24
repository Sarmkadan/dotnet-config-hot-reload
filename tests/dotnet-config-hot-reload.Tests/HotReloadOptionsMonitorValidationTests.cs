using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;

namespace ConfigHotReload.Tests;

public class HotReloadOptionsMonitorValidationTests
{
    private sealed class AppOptions
    {
        public string Name { get; set; } = string.Empty;
        public int Size { get; set; }
    }

    /// <summary>
    /// Wraps an in-memory configuration root so the values can be replaced between reloads.
    /// <c>MemoryConfigurationProvider</c> cannot overwrite an existing key, so each change builds a fresh root.
    /// </summary>
    private sealed class SwappableConfiguration : IConfiguration
    {
        private volatile IConfiguration _current;

        public SwappableConfiguration(IDictionary<string, string?> values) => _current = Build(values);

        public void Replace(IDictionary<string, string?> values) => _current = Build(values);

        public string? this[string key]
        {
            get => _current[key];
            set => throw new NotSupportedException("Use Replace to change values.");
        }

        public IEnumerable<IConfigurationSection> GetChildren() => _current.GetChildren();

        public IChangeToken GetReloadToken() => _current.GetReloadToken();

        public IConfigurationSection GetSection(string key) => _current.GetSection(key);

        private static IConfiguration Build(IDictionary<string, string?> values) =>
            new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static Dictionary<string, string?> Values(int size, string name = "alpha") => new()
    {
        ["Name"] = name,
        ["Size"] = size.ToString(),
    };

    private static IEnumerable<string> CollectErrors(AppOptions candidate)
    {
        if (candidate.Size < 0)
        {
            yield return "Size must be non-negative.";
        }

        if (candidate.Name.Length == 0)
        {
            yield return "Name must not be empty.";
        }
    }

    private static DelegateConfigValidator<AppOptions> NonNegativeSize() =>
        DelegateConfigValidator<AppOptions>.Require(o => o.Size >= 0, "Size must be non-negative.");

    [Fact]
    public void Constructor_InvalidInitialConfiguration_ThrowsWithValidatorError()
    {
        var config = new SwappableConfiguration(Values(-1));

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
            new HotReloadOptionsMonitor<AppOptions>(config, validator: NonNegativeSize()));

        Assert.Contains("Size must be non-negative.", ex.Message);
    }

    [Fact]
    public async Task Reload_ValidationFailureWithKeepLastGood_ReturnsNullKeepsSnapshotAndDoesNotNotify()
    {
        var config = new SwappableConfiguration(Values(1));
        var settings = new HotReloadSettings { KeepLastGoodOnValidationFailure = true };
        using var monitor = new HotReloadOptionsMonitor<AppOptions>(config, settings, NonNegativeSize());
        DateTimeOffset loadedAt = monitor.LastReloadedAt;
        int notifications = 0;
        using var subscription = monitor.OnChange(_ => notifications++);

        config.Replace(Values(-5));
        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.Null(result);
        Assert.Equal(1, monitor.CurrentValue.Size);
        Assert.Equal(1, monitor.Version);
        Assert.Equal(loadedAt, monitor.LastReloadedAt);
        Assert.Equal(0, notifications);
    }

    [Fact]
    public async Task Reload_ValidationFailureWithoutKeepLastGood_ThrowsWithAllErrorsAndKeepsSnapshot()
    {
        var config = new SwappableConfiguration(Values(1));
        var settings = new HotReloadSettings { KeepLastGoodOnValidationFailure = false };
        var validator = new DelegateConfigValidator<AppOptions>(CollectErrors);
        using var monitor = new HotReloadOptionsMonitor<AppOptions>(config, settings, validator);
        int notifications = 0;
        using var subscription = monitor.OnChange(_ => notifications++);

        config.Replace(Values(-5, name: string.Empty));
        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => monitor.ReloadAsync());

        Assert.Contains("Size must be non-negative.", ex.Message);
        Assert.Contains("Name must not be empty.", ex.Message);
        Assert.Equal(1, monitor.CurrentValue.Size);
        Assert.Equal("alpha", monitor.CurrentValue.Name);
        Assert.Equal(1, monitor.Version);
        Assert.Equal(0, notifications);
    }

    [Fact]
    public async Task Reload_ValidatorReceivesActiveInstanceOnReloadAndNullOnFirstLoad()
    {
        var config = new SwappableConfiguration(Values(1));
        var received = new List<AppOptions?>();
        var validator = new DelegateConfigValidator<AppOptions>((_, current) =>
        {
            received.Add(current);
            return ConfigValidationResult.Success;
        });
        using var monitor = new HotReloadOptionsMonitor<AppOptions>(config, validator: validator);
        AppOptions active = monitor.CurrentValue;

        Assert.Single(received);
        Assert.Null(received[0]);

        config.Replace(Values(2));
        await monitor.ReloadAsync();

        Assert.Equal(2, received.Count);
        Assert.Same(active, received[1]);
    }

    [Fact]
    public async Task Reload_ValidAfterRejected_SucceedsAndBumpsVersionByOne()
    {
        var config = new SwappableConfiguration(Values(1));
        using var monitor = new HotReloadOptionsMonitor<AppOptions>(config, validator: NonNegativeSize());

        config.Replace(Values(-5));
        Assert.Null(await monitor.ReloadAsync());
        long versionAfterRejection = monitor.Version;

        config.Replace(Values(3));
        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        Assert.Equal(versionAfterRejection + 1, monitor.Version);
        Assert.Equal(2, result!.Version);
        Assert.Equal(3, monitor.CurrentValue.Size);
        Assert.Equal(1, result.Previous.Size);
    }
}
