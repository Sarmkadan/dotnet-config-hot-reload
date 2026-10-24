using Microsoft.Extensions.Options;

namespace ConfigHotReload;

/// <summary>
/// Exposes an <see cref="IHotReloadOptions{TOptions}"/> through the <see cref="IOptionsMonitor{TOptions}"/> contract,
/// so existing code that depends on <see cref="IOptionsMonitor{TOptions}"/> can consume validated, atomically swapped snapshots.
/// Only the default (unnamed) options instance is supported.
/// </summary>
/// <typeparam name="TOptions">The strongly-typed options class bound from configuration.</typeparam>
public sealed class HotReloadOptionsMonitorAdapter<TOptions> : IOptionsMonitor<TOptions> where TOptions : class
{
    private readonly IHotReloadOptions<TOptions> _inner;

    /// <summary>
    /// Creates an adapter that forwards all <see cref="IOptionsMonitor{TOptions}"/> calls to <paramref name="inner"/>.
    /// </summary>
    /// <param name="inner">The hot-reload options source to wrap.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="inner"/> is <c>null</c>.</exception>
    public HotReloadOptionsMonitorAdapter(IHotReloadOptions<TOptions> inner)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    }

    /// <inheritdoc />
    public TOptions CurrentValue => _inner.CurrentValue;

    /// <summary>
    /// Returns the current snapshot for the default options name.
    /// </summary>
    /// <param name="name">The options name; <c>null</c>, empty or <see cref="Options.DefaultName"/> select the default instance.</param>
    /// <returns>The currently active, validated options snapshot.</returns>
    /// <exception cref="NotSupportedException">Thrown when <paramref name="name"/> names a non-default options instance.</exception>
    public TOptions Get(string? name)
    {
        if (!IsDefaultName(name))
        {
            throw new NotSupportedException(
                $"Named options are not supported by {nameof(HotReloadOptionsMonitorAdapter<TOptions>)}; requested name '{name}'.");
        }

        return _inner.CurrentValue;
    }

    /// <summary>
    /// Registers a listener invoked with the new snapshot after each successful, observable reload.
    /// </summary>
    /// <param name="listener">The listener receiving the current options and the default options name.</param>
    /// <returns>A disposable that unregisters the listener.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="listener"/> is <c>null</c>.</exception>
    public IDisposable OnChange(Action<TOptions, string?> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);

        return _inner.OnChange(change => listener(change.Current, Options.DefaultName));
    }

    private static bool IsDefaultName(string? name) =>
        string.IsNullOrEmpty(name) || name == Options.DefaultName;
}
