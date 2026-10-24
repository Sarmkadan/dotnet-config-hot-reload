using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ConfigHotReload.Tests;

public class HotReloadSettingsBindingTests
{
    private static IConfiguration BuildConfiguration(params (string Key, string? Value)[] entries) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(entries.ToDictionary(entry => entry.Key, entry => entry.Value))
            .Build();

    [Fact]
    public void AddHotReloadSettings_BindsDebounceAndSensitivePathsFromSection()
    {
        IConfiguration configuration = BuildConfiguration(
            ("HotReload:Debounce", "00:00:00.500"),
            ("HotReload:SensitivePaths:0", "Database.ConnectionString"));
        var services = new ServiceCollection();
        services.AddHotReloadSettings(configuration.GetSection("HotReload"));
        using var provider = services.BuildServiceProvider();

        HotReloadSettings settings = provider.GetRequiredService<IOptions<HotReloadSettings>>().Value;

        Assert.Equal(TimeSpan.FromMilliseconds(500), settings.Debounce);
        Assert.Single(settings.SensitivePaths);
        Assert.Contains("Database.ConnectionString", settings.SensitivePaths);
    }

    [Fact]
    public void AddHotReloadSettings_MissingKeys_KeepDefaults()
    {
        IConfiguration configuration = BuildConfiguration(("HotReload:Debounce", "00:00:01"));
        var services = new ServiceCollection();
        services.AddHotReloadSettings(configuration.GetSection("HotReload"));
        using var provider = services.BuildServiceProvider();

        HotReloadSettings settings = provider.GetRequiredService<IOptions<HotReloadSettings>>().Value;

        Assert.Equal(TimeSpan.FromSeconds(1), settings.Debounce);
        Assert.Equal(8, settings.MaxDiffDepth);
        Assert.Empty(settings.SensitivePaths);
    }

    [Fact]
    public void AddHotReloadSettings_MaxDiffDepthZero_ThrowsOptionsValidationException()
    {
        IConfiguration configuration = BuildConfiguration(("HotReload:MaxDiffDepth", "0"));
        var services = new ServiceCollection();
        services.AddHotReloadSettings(configuration.GetSection("HotReload"));
        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<HotReloadSettings>>().Value);
    }
}
