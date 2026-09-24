# dotnet-config-hot-reload

Live-reload `appsettings` with zero-downtime, diff notification and validation.

## Features

- Atomic snapshot swap: readers never see a half-applied configuration
- Validation gate: invalid reloads are rejected, last-good snapshot stays live
- Property-level diff (`Database.Pool.MaxSize: 10 -> 20`) delivered to subscribers
- Debounced reload to absorb editor save bursts
- Sensitive path masking in change notifications
- Monotonic version + timestamp per snapshot

## Quick start

```csharp
using ConfigHotReload;

var config = new ConfigurationBuilder()
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .Build();

var monitor = new HotReloadOptionsMonitor<DatabaseOptions>(
    config.GetSection("Database"),
    new HotReloadSettings { Debounce = TimeSpan.FromMilliseconds(500) },
    validator: new DatabaseOptionsValidator());

using var sub = monitor.OnChange(change =>
{
    foreach (var c in change.Changes)
        Console.WriteLine($"v{change.Version} {c.Path}: {c.OldValue} -> {c.NewValue}");
});

var current = monitor.CurrentValue; // always validated, always consistent
```

## Installation

```
dotnet add package ConfigHotReload
```

Targets `net8.0`.

## License

MIT - see [LICENSE](LICENSE).
