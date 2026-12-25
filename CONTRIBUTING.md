# Contributing

Issues and pull requests are welcome. Never attach real logs, screenshots or credentials, only made-up ones.

## Ground rules

- **An export must not depend on what was redacted.** Do not add blur, pixelation or anything else that computes new
  pixels from covered ones. Changes to the export need a test like `ExportsDoNotDependOnWhatWasCovered`.
- **The original is only read.** All writing goes through `SafeFileWriter`.
- **No network code, telemetry or automatic saving.**
- **Do not promise complete detection,** in the application or in the documentation.
- **New detection rules** need tests for matches and for harmless text that looks similar, and a row in
  [docs/detection-rules.md](docs/detection-rules.md) with their gaps. Use `DetectionRules.Create`, so that the pattern runs
  on the non-backtracking engine.
- **Made-up test data.** Use `example.com`, 192.0.2.0/24 and 2001:db8::/32. Put token-like values together at run time, so
  that secret scanners stay quiet.

## Development

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```console
dotnet build -warnaserror
dotnet test
dotnet format --verify-no-changes
sh scripts/update-examples.sh       # after changing the redaction or the examples
sh scripts/update-screenshots.sh    # after changing the user interface
```

`LocalRedactStudio.Core` holds the redaction and has no user interface. `LocalRedactStudio.App` holds the Avalonia
application. Its tests drive the real window on Avalonia's headless platform.

Use a conventional prefix for commits (`feat:`, `fix:`, `docs:`, `test:`, `build:`, `ci:`) and update `CHANGELOG.md`.
Contributions are licensed under the [MIT licence](LICENSE).
