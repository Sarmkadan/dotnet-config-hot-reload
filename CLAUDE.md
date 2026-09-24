# dotnet-config-hot-reload

## Commands

```
dotnet build
dotnet test
dotnet pack src/dotnet-config-hot-reload -c Release
```

## Architecture

- `src/dotnet-config-hot-reload/` - library `ConfigHotReload` (net8.0)
  - `IHotReloadOptions<T>` - public read API: `CurrentValue`, `Version`, `ReloadAsync`
  - `IConfigChangeNotifier<T>` - `OnChange` subscription, fires only on real diffs
  - `IConfigValidator<T>` - gate before promoting a candidate snapshot
  - `HotReloadOptionsMonitor<T>` - the implementation (bind -> validate -> diff -> atomic swap)
  - `HotReloadSettings` - tunables (debounce, keep-last-good, sensitive paths)
  - `ConfigChangeSet<T>` / `ConfigPropertyChange` / `ConfigValidationResult` - records
- `tests/dotnet-config-hot-reload.Tests/` - xUnit

## Conventions

- File-scoped namespaces, 4 spaces, braces always
- Nullable enabled, warnings are errors (`Directory.Build.props`)
- XML docs on all public members (`GenerateDocumentationFile` is on)
- Records for immutable data, `sealed` by default
- No third-party deps beyond `Microsoft.Extensions.*`
