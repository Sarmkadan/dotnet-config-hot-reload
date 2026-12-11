using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ConfigHotReload.Tests;

public class ServiceCollectionSettingsIntegrationTests
{
    private sealed class AppOptions
    {
        public string Name { get; set; } = string.Empty;
        public int Size { get; set; }
    }

    private sealed class OtherOptions
    {
        public string Name { get; set; } = string.Empty;
    }

    private static IConfigurationRoot BuildConfiguration(params (string Key, string? Value)[] extra)
    {
        var values = new Dictionary<string, string?>
        {
            ["App:Name"] = "alpha",
            ["App:Size"] = "3",
        };
        foreach (var (key, value) in extra)
        {
            values[key] = value;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    [Fact]
    public async Task AddHotReloadOptions_WithBoundSettings_MasksConfiguredSensitivePaths()
    {
        IConfigurationRoot config = BuildConfiguration(("HotReload:SensitivePaths:0", "Name"));
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddHotReloadSettings(config.GetSection("HotReload"));
        services.AddHotReloadOptions<AppOptions>("App");
        using var provider = services.BuildServiceProvider();
        var monitor = provider.GetRequiredService<IHotReloadOptions<AppOptions>>();

        config["App:Name"] = "beta";
        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        ConfigPropertyChange change = Assert.Single(result!.Changes);
        Assert.Equal("Name", change.Path);
        Assert.Equal("***", change.OldValue);
        Assert.Equal("***", change.NewValue);
    }

    [Fact]
    public async Task AddHotReloadOptions_WithBoundSettings_HonoursSuppressNoOpReloadsFalse()
    {
        IConfigurationRoot config = BuildConfiguration(("HotReload:SuppressNoOpReloads", "false"));
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddHotReloadSettings(config.GetSection("HotReload"));
        services.AddHotReloadOptions<AppOptions>("App");
        using var provider = services.BuildServiceProvider();
        var monitor = provider.GetRequiredService<IHotReloadOptions<AppOptions>>();

        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        Assert.Empty(result!.Changes);
        Assert.Equal(2, result.Version);
        Assert.Equal(2, monitor.Version);
    }

    [Fact]
    public async Task AddHotReloadOptions_ConfigureCallback_OverridesBoundSettings()
    {
        IConfigurationRoot config = BuildConfiguration(("HotReload:SuppressNoOpReloads", "false"));
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddHotReloadSettings(config.GetSection("HotReload"));
        services.AddHotReloadOptions<AppOptions>("App", settings => settings.SuppressNoOpReloads = true);
        using var provider = services.BuildServiceProvider();
        var monitor = provider.GetRequiredService<IHotReloadOptions<AppOptions>>();

        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.Null(result);
        Assert.Equal(1, monitor.Version);
    }

    [Fact]
    public async Task AddHotReloadOptions_TwoOptionTypes_ConfigureCallbackDoesNotLeak()
    {
        IConfigurationRoot config = BuildConfiguration(("HotReload:Debounce", "00:00:00.100"));
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddHotReloadSettings(config.GetSection("HotReload"));
        services.AddHotReloadOptions<AppOptions>("App", settings => settings.SensitivePaths.Add("Name"));
        services.AddHotReloadOptions<OtherOptions>("App");
        using var provider = services.BuildServiceProvider();
        var masked = provider.GetRequiredService<IHotReloadOptions<AppOptions>>();
        var raw = provider.GetRequiredService<IHotReloadOptions<OtherOptions>>();

        config["App:Name"] = "beta";
        ConfigChangeSet<AppOptions>? maskedResult = await masked.ReloadAsync();
        ConfigChangeSet<OtherOptions>? rawResult = await raw.ReloadAsync();

        Assert.NotNull(maskedResult);
        Assert.Equal("***", Assert.Single(maskedResult!.Changes).OldValue);
        Assert.NotNull(rawResult);
        ConfigPropertyChange rawChange = Assert.Single(rawResult!.Changes);
        Assert.Equal("alpha", rawChange.OldValue);
        Assert.Equal("beta", rawChange.NewValue);
    }

    [Fact]
    public async Task AddHotReloadOptions_SettingsRegisteredAfterOptions_StillApplied()
    {
        IConfigurationRoot config = BuildConfiguration(("HotReload:SuppressNoOpReloads", "false"));
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddHotReloadOptions<AppOptions>("App");
        services.AddHotReloadSettings(config.GetSection("HotReload"));
        using var provider = services.BuildServiceProvider();
        var monitor = provider.GetRequiredService<IHotReloadOptions<AppOptions>>();

        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.NotNull(result);
        Assert.Empty(result!.Changes);
        Assert.Equal(2, monitor.Version);
    }

    [Fact]
    public void AddHotReloadOptions_InvalidBoundSettings_ThrowsOptionsValidationExceptionOnResolve()
    {
        IConfigurationRoot config = BuildConfiguration(("HotReload:MaxDiffDepth", "0"));
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddHotReloadSettings(config.GetSection("HotReload"));
        services.AddHotReloadOptions<AppOptions>("App");
        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IHotReloadOptions<AppOptions>>());
    }

    [Fact]
    public async Task AddHotReloadOptions_WithoutBoundSettings_UsesDefaults()
    {
        IConfigurationRoot config = BuildConfiguration();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddHotReloadOptions<AppOptions>("App");
        using var provider = services.BuildServiceProvider();
        var monitor = provider.GetRequiredService<IHotReloadOptions<AppOptions>>();

        ConfigChangeSet<AppOptions>? result = await monitor.ReloadAsync();

        Assert.Null(result);
        Assert.Equal(1, monitor.Version);
    }
}
