using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ConfigHotReload;

/// <summary>
/// Registers hot-reloadable options in an <see cref="IServiceCollection"/>.
/// </summary>
public static class HotReloadServiceCollectionExtensions
{
    /// <summary>
    /// Registers a singleton <see cref="HotReloadOptionsMonitor{TOptions}"/> bound to <paramref name="section"/>,
    /// together with <see cref="IHotReloadOptions{TOptions}"/>, <see cref="IConfigChangeNotifier{TOptions}"/>
    /// and <see cref="IOptionsMonitor{TOptions}"/> forwarding to the same instance.
    /// An <see cref="IConfigValidator{TOptions}"/> registered in the container is picked up automatically.
    /// </summary>
    /// <remarks>
    /// Monitor settings are resolved in this order, lowest to highest precedence: built-in defaults, the values bound by
    /// <see cref="AddHotReloadSettings"/> (in any registration order), then <paramref name="configure"/>.
    /// The bound settings are read when the monitor is first resolved; an invalid section throws
    /// <see cref="OptionsValidationException"/> at that point rather than here.
    /// </remarks>
    /// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
    /// <param name="services">The service collection to add the registrations to.</param>
    /// <param name="section">The configuration section to bind.</param>
    /// <param name="configure">Optional callback applied last, after the defaults and the bound settings, so its assignments win. Affects only this options type.</param>
    /// <returns>The same <paramref name="services"/> instance, for chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> or <paramref name="section"/> is <c>null</c>.</exception>
    public static IServiceCollection AddHotReloadOptions<TOptions>(
        this IServiceCollection services,
        IConfiguration section,
        Action<HotReloadSettings>? configure = null)
        where TOptions : class, new()
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(section);

        return AddCore<TOptions>(services, _ => section, configure);
    }

    /// <summary>
    /// Registers a singleton <see cref="HotReloadOptionsMonitor{TOptions}"/> bound to the section at
    /// <paramref name="sectionPath"/> of the <see cref="IConfiguration"/> resolved from the service provider.
    /// The section is resolved lazily, when the monitor is first requested.
    /// </summary>
    /// <remarks>
    /// Monitor settings are resolved in this order, lowest to highest precedence: built-in defaults, the values bound by
    /// <see cref="AddHotReloadSettings"/> (in any registration order), then <paramref name="configure"/>.
    /// The bound settings are read when the monitor is first resolved; an invalid section throws
    /// <see cref="OptionsValidationException"/> at that point rather than here.
    /// </remarks>
    /// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
    /// <param name="services">The service collection to add the registrations to.</param>
    /// <param name="sectionPath">The path of the configuration section to bind, e.g. <c>"Database"</c>.</param>
    /// <param name="configure">Optional callback applied last, after the defaults and the bound settings, so its assignments win. Affects only this options type.</param>
    /// <returns>The same <paramref name="services"/> instance, for chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="sectionPath"/> is <c>null</c>, empty or whitespace.</exception>
    public static IServiceCollection AddHotReloadOptions<TOptions>(
        this IServiceCollection services,
        string sectionPath,
        Action<HotReloadSettings>? configure = null)
        where TOptions : class, new()
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionPath);

        return AddCore<TOptions>(
            services,
            provider => provider.GetRequiredService<IConfiguration>().GetSection(sectionPath),
            configure);
    }

    /// <summary>
    /// Binds <see cref="HotReloadSettings"/> from <paramref name="section"/> through the standard options pipeline.
    /// <see cref="HotReloadSettingsValidator"/> is registered as <see cref="IValidateOptions{TOptions}"/> and runs when the
    /// host starts, so an invalid section fails fast instead of surfacing on first use.
    /// </summary>
    /// <remarks>
    /// The bound values are applied to every monitor registered with <c>AddHotReloadOptions</c>, regardless of
    /// registration order. A <c>configure</c> callback passed to <c>AddHotReloadOptions</c> overrides them for that type.
    /// Sensitive paths are unioned with the callback's additions; they are never removed.
    /// </remarks>
    /// <param name="services">The service collection to add the registrations to.</param>
    /// <param name="section">The configuration section holding the <see cref="HotReloadSettings"/> keys, e.g. <c>HotReload</c>.</param>
    /// <returns>The same <paramref name="services"/> instance, for chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> or <paramref name="section"/> is <c>null</c>.</exception>
    public static IServiceCollection AddHotReloadSettings(this IServiceCollection services, IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(section);

        services.AddOptions<HotReloadSettingsBindingModel>()
            .Bind(section);
        services.AddOptions<HotReloadSettings>()
            .Configure<IOptions<HotReloadSettingsBindingModel>>((settings, source) => settings.AssignUnchecked(source.Value))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<HotReloadSettings>, HotReloadSettingsValidator>();

        return services;
    }

    private static IServiceCollection AddCore<TOptions>(
        IServiceCollection services,
        Func<IServiceProvider, IConfiguration> sectionFactory,
        Action<HotReloadSettings>? configure)
        where TOptions : class, new()
    {
        services.AddSingleton(provider =>
        {
            IOptions<HotReloadSettings>? bound = provider.GetService<IOptions<HotReloadSettings>>();
            HotReloadSettings settings = bound is null ? new HotReloadSettings() : CopySettings(bound.Value);
            configure?.Invoke(settings);

            return new HotReloadOptionsMonitor<TOptions>(
                sectionFactory(provider),
                settings,
                provider.GetService<IConfigValidator<TOptions>>());
        });

        services.AddSingleton<IHotReloadOptions<TOptions>>(
            provider => provider.GetRequiredService<HotReloadOptionsMonitor<TOptions>>());
        services.AddSingleton<IConfigChangeNotifier<TOptions>>(
            provider => provider.GetRequiredService<HotReloadOptionsMonitor<TOptions>>());
        services.AddSingleton<IOptionsMonitor<TOptions>>(
            provider => new HotReloadOptionsMonitorAdapter<TOptions>(
                provider.GetRequiredService<IHotReloadOptions<TOptions>>()));

        return services;
    }

    /// <summary>
    /// Copies <paramref name="source"/> into a new instance. Each monitor needs its own copy, because a per-type
    /// <c>configure</c> callback must not change the shared <see cref="IOptions{TOptions}"/> value seen by other monitors.
    /// </summary>
    private static HotReloadSettings CopySettings(HotReloadSettings source)
    {
        var copy = new HotReloadSettings
        {
            Debounce = source.Debounce,
            KeepLastGoodOnValidationFailure = source.KeepLastGoodOnValidationFailure,
            SuppressNoOpReloads = source.SuppressNoOpReloads,
            MaxDiffDepth = source.MaxDiffDepth,
        };
        copy.SensitivePaths.UnionWith(source.SensitivePaths);

        return copy;
    }
}
