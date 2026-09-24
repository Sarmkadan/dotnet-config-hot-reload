# Contributing

## Build

```
dotnet build
```

Warnings are errors. Fix them, do not suppress them.

## Test

```
dotnet test
```

Every public behavior change needs a test in `tests/dotnet-config-hot-reload.Tests`.

## Pull requests

1. Branch from `main`, one concern per PR.
2. Follow `.editorconfig` (file-scoped namespaces, braces always, 4 spaces).
3. XML-doc all public members.
4. `dotnet build && dotnet test` must pass locally.
5. Describe the *why* in the PR body; the diff shows the *what*.
