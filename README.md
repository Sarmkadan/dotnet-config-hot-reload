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

## Validation

An optional `IConfigValidator<TOptions>` runs on every candidate before it is promoted to the current snapshot.
It receives the newly bound `candidate` and the active `current` value (`null` on the first load), so it can check
the candidate on its own or compare it with what is live. A failed result discards the candidate; see
[Failure behaviour](#failure-behaviour).

### Hand-written validator

```csharp
using ConfigHotReload;

public sealed class DatabaseOptions
{
    public string ConnectionString { get; set; } = string.Empty;
    public PoolOptions Pool { get; set; } = new();
}

public sealed class PoolOptions
{
    public int MaxSize { get; set; } = 10;
}

public sealed class DatabaseOptionsValidator : IConfigValidator<DatabaseOptions>
{
    public ConfigValidationResult Validate(DatabaseOptions candidate, DatabaseOptions? current)
    {
        List<string> errors = [];

        if (string.IsNullOrWhiteSpace(candidate.ConnectionString))
        {
            errors.Add("ConnectionString is required.");
        }

        if (candidate.Pool.MaxSize < 1)
        {
            errors.Add("Pool.MaxSize must be at least 1.");
        }

        // Reject a change that shrinks the pool below the value currently in use.
        if (current is not null && candidate.Pool.MaxSize < current.Pool.MaxSize)
        {
            errors.Add($"Pool.MaxSize cannot shrink below the active value ({current.Pool.MaxSize}).");
        }

        return errors.Count == 0
            ? ConfigValidationResult.Success
            : ConfigValidationResult.Fail(errors.ToArray());
    }
}
```

`ConfigValidationResult.Fail` takes one or more messages; an empty message is rejected. `Success` is a shared instance.

### Data annotations

`DataAnnotationsConfigValidator<TOptions>` applies `System.ComponentModel.DataAnnotations` attributes instead:

```csharp
using System.ComponentModel.DataAnnotations;
using ConfigHotReload;

public sealed class DatabaseOptions
{
    [Required]
    public string ConnectionString { get; set; } = string.Empty;

    public PoolOptions Pool { get; set; } = new();
}

public sealed class PoolOptions
{
    [Range(1, 500)]
    public int MaxSize { get; set; } = 10;
}

IConfigValidator<DatabaseOptions> validator = new DataAnnotationsConfigValidator<DatabaseOptions>();
```

Nested class properties are validated by default, and their failures are prefixed with the property path, for example
`Pool.MaxSize: The field MaxSize must be between 1 and 500.`. This validator does not use `current`; it checks the
candidate alone.

### Combining validators

`CompositeConfigValidator<TOptions>` runs every inner validator in order, even after a failure, and merges their
errors. Messages are de-duplicated only when their text is identical, so a rule expressed twice (for example
`[Required]` and a hand-written null check) is reported twice. `DelegateConfigValidator<TOptions>.Require` builds a
one-rule validator from a predicate:

```csharp
var validator = new CompositeConfigValidator<DatabaseOptions>(
    new DatabaseOptionsValidator(),
    new DataAnnotationsConfigValidator<DatabaseOptions>(),
    DelegateConfigValidator<DatabaseOptions>.Require(
        o => (o.ConnectionString ?? string.Empty).Contains("Database=", StringComparison.OrdinalIgnoreCase),
        "ConnectionString must contain Database=."));

var monitor = new HotReloadOptionsMonitor<DatabaseOptions>(
    config.GetSection("Database"),
    validator: validator);
```

### Failure behaviour

`HotReloadSettings.KeepLastGoodOnValidationFailure` (default `true`) controls what happens when a reload is rejected.
With `true`, the rejected candidate is discarded, the last-good snapshot stays active, and `ReloadAsync` returns `null`.
With `false`, the snapshot still stays active, but `ReloadAsync` throws `InvalidOperationException` with the validation
messages. Reloads triggered by file changes run through the debounced path, which does not throw; a failure there is
raised on `ReloadFailed` instead. Note that `ReloadAsync` also returns `null` for a suppressed no-op reload
(`SuppressNoOpReloads`), so compare `Version` if you need to tell the two cases apart.

The initial load has no last-good value to fall back to. An invalid configuration always throws
`InvalidOperationException` from the `HotReloadOptionsMonitor<TOptions>` constructor, regardless of
`KeepLastGoodOnValidationFailure`.

## Installation

```
dotnet add package ConfigHotReload
```

Targets `net8.0`.

## License

MIT - see [LICENSE](LICENSE).
