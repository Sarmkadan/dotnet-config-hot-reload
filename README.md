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
`Pool.MaxSize: The field MaxSize must be between 1 and 500.`. Model elements of lists, arrays and dictionaries are
validated too, addressed by index or key: `Endpoints[1].Port: The field Port must be between 1 and 65535.` or
`Tenants[acme].Name: ...`. Null, string and scalar elements are not validated. This validator does not use `current`; it
checks the candidate alone.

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

## Change notifications

### Subscribing

`OnChange` registers a callback that receives a `ConfigChangeSet<TOptions>` after every successful reload that
produces an observable change. Disposing the returned subscription unregisters the callback. Disposing it more than
once is harmless. After the monitor itself is disposed, `OnChange` throws `ObjectDisposedException`.

```csharp
using ConfigHotReload;

IConfigChangeNotifier<DatabaseOptions> notifier = monitor;

using IDisposable subscription = notifier.OnChange(change =>
{
    Console.WriteLine($"v{change.Version} at {change.Timestamp:O}: {change.Changes.Count} change(s)");
});
```

A throwing subscriber does not stop the others. The new snapshot is already active when the exception surfaces: a
manual `ReloadAsync` call throws an `AggregateException` containing the subscriber failures, and a debounced reload
raises `ReloadFailed` instead.

### Change set shape

`ConfigChangeSet<TOptions>` is a record with these members:

| Member     | Meaning                                                                          |
|------------|----------------------------------------------------------------------------------|
| `Previous` | The snapshot that was active before the reload.                                  |
| `Current`  | The snapshot that is active after the reload.                                    |
| `Version`  | The version assigned to `Current`. It starts at 1 and increases by one per reload. |
| `Changes`  | The property-level differences, sorted by `Path` (ordinal, with collection indexes in numeric order). |
| `Timestamp`| The UTC time the swap was committed.                                             |

Each `ConfigPropertyChange` has a `Path`, an `OldValue` and a `NewValue`. Paths are relative to the options root, not
to the configuration section being bound, and nested properties are joined with dots. Elements of a collection are
addressed by index, so `Hosts[0]` is the first host. Dictionary entries are addressed by key, e.g. `Labels[env]`. Elements
that exist on only one side are reported with `null` on the missing side: a simple value such as `Hosts[3]` is reported whole, while a complex element is reported per property, e.g. `Users[1].Name: null -> bob`.

```csharp
foreach (ConfigPropertyChange c in change.Changes)
{
    // Pool.MaxSize: 10 -> 20
    // Hosts[0]: db1 -> db2
    Console.WriteLine($"{c.Path}: {c.OldValue} -> {c.NewValue}");
}
```

### Masking secrets

`HotReloadSettings.SensitivePaths` lists paths whose values are hidden in `Changes`. Matching is case-insensitive, and
an entry takes one of three forms:

- **Exact path:** `ConnectionString` masks only that property.
- **Parent prefix:** `Credentials` masks `Credentials` and every path beneath it, such as `Credentials.Password` or
  `Credentials.Keys[0]`.
- **Wildcard:** `Tokens.*` masks the descendants of `Tokens`, such as `Tokens.Primary`, but not `Tokens` itself.
- **Element property:** `Users.Password` masks `Password` on every element of `Users`, such as `Users[0].Password` and
  `Users[12].Password`. An index narrows it: `Users[1].Password` masks only index 1, and `Users[*].Password` masks every index explicitly.
- **Single-name wildcard:** `*.Password` masks `Password` under any top-level section, such as `Db.Password`, but not
  `Db.Pool.Password`. A lone `*` masks every change. A change that reports a whole object containing a sensitive path (for example, `Credentials` when `Credentials.Password` is listed) is masked as a whole.

```csharp
var settings = new HotReloadSettings();
settings.SensitivePaths.Add("ConnectionString");
settings.SensitivePaths.Add("Credentials");
settings.SensitivePaths.Add("Tokens.*");

var monitor = new HotReloadOptionsMonitor<DatabaseOptions>(config.GetSection("Database"), settings);
```

With that configuration, a changed connection string is reported as masked values:

```csharp
foreach (ConfigPropertyChange c in change.Changes)
{
    // ConnectionString: *** -> ***
    Console.WriteLine($"{c.Path}: {c.OldValue} -> {c.NewValue}");
}
```

Masking replaces non-null values with `***` and keeps `null` as `null`, so an added or removed secret is still visible.
Masking applies only to `Changes`. `Previous` and `Current` hold the real values, so do not log them.

### Tuning reloads

- `Debounce` (default 250 ms, allowed range 0 to 5 minutes) sets the quiet period that must pass after the last
  file-change token before a reload runs. Raise it if your editor saves in bursts.
- `SuppressNoOpReloads` (default `true`) controls reloads with no diff. When `true`, they neither bump `Version` nor
  notify subscribers. When `false`, `Version` still increases and subscribers receive a change set with an empty
  `Changes` list.

```csharp
var settings = new HotReloadSettings
{
    Debounce = TimeSpan.FromMilliseconds(500),
    SuppressNoOpReloads = true,
};
```

Setting `Debounce` outside its range throws `ArgumentOutOfRangeException`.

### Forcing a reload

`ReloadAsync` reloads immediately, bypassing the debounce window. It publishes the change set to subscribers before
it returns. It returns `null` when nothing changed or when the validator rejected the candidate and
`KeepLastGoodOnValidationFailure` is `true`. Compare `Version` before and after the call if you need to tell those
apart.

```csharp
ConfigChangeSet<DatabaseOptions>? change = await monitor.ReloadAsync();
```

### Formatting for logs

`ConfigChangeSetFormatter.Format` renders a whole reload as a multi-line report. It starts with a header such as
`Config reloaded to v3 at <timestamp> (1 change(s))`, followed by one line per change such as `v3 Pool.MaxSize: 10 -> 20`.
Strings are wrapped in double quotes and `null` is shown as `<null>`. A masked value is therefore rendered as `"***"`. Quotes, backslashes and control characters (including line breaks) are escaped so that each change stays on one line, and date and time values use the ISO-8601 round-trip (`"O"`) format.
`FormatLines` returns the per-change lines without the header, and `Describe` renders a single `ConfigPropertyChange`.

```csharp
monitor.OnChange(change => logger.LogInformation("{Report}", ConfigChangeSetFormatter.Format(change)));
```

### Using `IOptionsMonitor<T>`

When existing code expects `IOptionsMonitor<T>`, wrap the monitor in `HotReloadOptionsMonitorAdapter<T>`. It
forwards `CurrentValue` and `OnChange` to the monitor and exposes the same validated, atomically swapped snapshots.
The adapter supports only the default options name. `Get` with any other name throws `NotSupportedException`. Its
`OnChange` listener receives only the new options instance, not the diff.

```csharp
using Microsoft.Extensions.Options;
using ConfigHotReload;

IOptionsMonitor<DatabaseOptions> options = new HotReloadOptionsMonitorAdapter<DatabaseOptions>(monitor);
```

## Thread-safety

Each reload binds, validates, diffs and swaps under a single lock, so reloads are serialized and every diff is taken
against the snapshot it replaces. The active state lives in one immutable `ConfigSnapshot` held in a volatile field, so
a single read of `CurrentValue`, `Version` or `LastReloadedAt` never sees a half-applied configuration. Reading two of
these properties in sequence makes two separate reads, so a swap can land between them; take matching values from one
`ConfigChangeSet` instead. Subscribers run on the thread that performed the reload (the caller of `ReloadAsync`, or a
thread-pool thread for a debounced reload) and outside the reload lock, so a callback may call back into the monitor.
Change sets are delivered to subscribers strictly in version order, even when reloads race on different threads: a
change set is delivered only after the previous one has reached all subscribers. A reload requested from inside a
callback is committed immediately and its `ReloadAsync` returns the change set, but it is delivered only after the
current change set has reached all subscribers. For the same reason, a callback must not block on another thread's
reload, because that reload cannot deliver until the callback returns.

## Installation

```
dotnet add package ConfigHotReload
```

Targets `net8.0`.

## License

MIT - see [LICENSE](LICENSE).
