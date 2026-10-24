using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ConfigHotReload.Tests;

public class ServiceCollectionExtensionsTests
{
    private sealed class AppOptions
    {
        public string Name { get; set; } = string.Empty;
        public int Size { get; set; }
    }

    private sealed class RecordingValidator : IConfigValidator<AppOptions>
    {
        private readonly ConfigValidationResult _result;

        public RecordingValidator(ConfigValidationResult? result = null) => _result = result ?? ConfigValidationResult.Success;

        public List<AppOptions> Candidates { get; } = new();

        public ConfigValidationResult Validate(AppOptions candidate, AppOptions? current)
        {
            Candidates.Add(candidate);
            return _result;
        }
    }

    private static IConfiguration BuildConfiguration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:Name"] = "alpha",
                ["App:Size"] = "3",
            })
            .Build();

    [Fact]
    public void AddHotReloadOptions_SectionPath_ResolvesSameInstanceForHotReloadAndNotifierContracts()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(BuildConfiguration());
        services.AddHotReloadOptions<AppOptions>("App");
        using var provider = services.BuildServiceProvider();

        var hotReload = provider.GetRequiredService<IHotReloadOptions<AppOptions>>();
        var notifier = provider.GetRequiredService<IConfigChangeNotifier<AppOptions>>();

        Assert.Same(hotReload, notifier);
        Assert.Same(provider.GetRequiredService<HotReloadOptionsMonitor<AppOptions>>(), hotReload);
    }

    [Fact]
    public void AddHotReloadOptions_SectionPath_BindsSectionFromResolvedConfiguration()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(BuildConfiguration());
        services.AddHotReloadOptions<AppOptions>("App");
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IHotReloadOptions<AppOptions>>();

        Assert.Equal("alpha", options.CurrentValue.Name);
        Assert.Equal(3, options.CurrentValue.Size);
    }

    [Fact]
    public void AddHotReloadOptions_Section_BindsGivenSectionAndExposesOptionsMonitorAdapter()
    {
        var services = new ServiceCollection();
        services.AddHotReloadOptions<AppOptions>(BuildConfiguration().GetSection("App"));
        using var provider = services.BuildServiceProvider();

        var optionsMonitor = provider.GetRequiredService<IOptionsMonitor<AppOptions>>();

        Assert.IsType<HotReloadOptionsMonitorAdapter<AppOptions>>(optionsMonitor);
        Assert.Equal(3, optionsMonitor.CurrentValue.Size);
    }

    [Fact]
    public void AddHotReloadOptions_ValidatorRegisteredSeparately_IsPickedUpOnInitialLoad()
    {
        var validator = new RecordingValidator();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(BuildConfiguration());
        services.AddSingleton<IConfigValidator<AppOptions>>(validator);
        services.AddHotReloadOptions<AppOptions>("App");
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IHotReloadOptions<AppOptions>>();

        Assert.Single(validator.Candidates);
        Assert.Equal("alpha", validator.Candidates[0].Name);
        Assert.Equal("alpha", options.CurrentValue.Name);
    }

    [Fact]
    public void AddHotReloadOptions_ValidatorRejectsInitialConfiguration_ThrowsOnResolution()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(BuildConfiguration());
        services.AddSingleton<IConfigValidator<AppOptions>>(
            new RecordingValidator(ConfigValidationResult.Fail("Size is rejected.")));
        services.AddHotReloadOptions<AppOptions>("App");
        using var provider = services.BuildServiceProvider();

        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IHotReloadOptions<AppOptions>>());
    }

    [Fact]
    public void AddHotReloadOptions_ConfigureCallback_IsAppliedToSettings()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(BuildConfiguration());
        services.AddHotReloadOptions<AppOptions>("App", settings => settings.MaxDiffDepth = 0);
        using var provider = services.BuildServiceProvider();

        // The setter rejects 0, so resolution failing with this parameter proves the callback ran.
        var ex = Assert.Throws<ArgumentOutOfRangeException>(
            () => provider.GetRequiredService<IHotReloadOptions<AppOptions>>());

        Assert.Equal("MaxDiffDepth", ex.ParamName);
    }

    [Fact]
    public void AddHotReloadOptions_NullServices_Throws()
    {
        Assert.Throws<ArgumentNullException>(
            () => HotReloadServiceCollectionExtensions.AddHotReloadOptions<AppOptions>(null!, "App"));
        Assert.Throws<ArgumentNullException>(
            () => HotReloadServiceCollectionExtensions.AddHotReloadOptions<AppOptions>(null!, BuildConfiguration()));
    }

    [Fact]
    public void AddHotReloadOptions_NullSection_Throws()
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentNullException>(
            () => services.AddHotReloadOptions<AppOptions>((IConfiguration)null!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AddHotReloadOptions_EmptySectionPath_Throws(string? sectionPath)
    {
        var services = new ServiceCollection();

        Assert.ThrowsAny<ArgumentException>(() => services.AddHotReloadOptions<AppOptions>(sectionPath!));
    }
}
