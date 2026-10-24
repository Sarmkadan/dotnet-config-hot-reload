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
    /// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
    /// <param name="services">The service collection to add the registrations to.</param>
    /// <param name="section">The configuration section to bind.</param>
    /// <param name="configure">Optional callback applied on top of the default <see cref="HotReloadSettings"/>.</param>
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
    /// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
    /// <param name="services">The service collection to add the registrations to.</param>
    /// <param name="sectionPath">The path of the configuration section to bind, e.g. <c>"Database"</c>.</param>
    /// <param name="configure">Optional callback applied on top of the default <see cref="HotReloadSettings"/>.</param>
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

    private static IServiceCollection AddCore<TOptions>(
        IServiceCollection services,
        Func<IServiceProvider, IConfiguration> sectionFactory,
        Action<HotReloadSettings>? configure)
        where TOptions : class, new()
    {
        services.AddSingleton(provider =>
        {
            var settings = new HotReloadSettings();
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
}
