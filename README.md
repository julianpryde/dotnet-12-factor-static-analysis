# Twelve-Factor static analysis for .NET

Finds code and configuration in .NET solutions that breaks the [twelve-factor app](https://12factor.net)
methodology: secrets in source, branching on environment names, hardcoded connection strings and
ports, PID files, per-process Data Protection keys, file log sinks, and more as the rule set grows.

It comes in two parts that share one rule catalog and one config file:

- **TwelveFactor.Analyzers**: a NuGet package of Roslyn analyzers. Findings appear in the IDE and
  the build like any other warning.
- **TwelveFactor.Cli** (`twelvefactor`): a `dotnet tool` that loads a whole solution, runs the
  analyzers, scans settings and logging config files, and writes a per-factor report, JSON or
  SARIF for GitHub code scanning.

> A clean report means no known patterns were found, not that the app is twelve-factor compliant.

## Rules

Phase 1 implements eight of the 52 planned rules. `twelvefactor rules` lists the full catalog.

| Rule | Factor | What it flags |
|------|--------|---------------|
| [TF0301](docs/rules/TF0301.md) | III Config | Secrets in code: passwords, keys and tokens in string literals |
| [TF0302](docs/rules/TF0302.md) | III Config | Secrets in checked-in settings files |
| [TF0304](docs/rules/TF0304.md) | III Config | Branching on the environment name outside the host |
| [TF0401](docs/rules/TF0401.md) | IV Backing services | Hardcoded connection strings, hosts and URLs given to service clients |
| [TF0605](docs/rules/TF0605.md) | VI Processes | Data Protection keys that are not shared between instances |
| [TF0701](docs/rules/TF0701.md) | VII Port binding | Hardcoded listen ports and addresses |
| [TF0801](docs/rules/TF0801.md) | VIII Concurrency | PID files and daemonizing |
| [TF1101](docs/rules/TF1101.md) | XI Logs | File and event-log sinks, in code and in logging config |
| [TF0001](docs/rules/TF0001.md) | Tool | Invalid `twelvefactor.json` |
| [TF0002](docs/rules/TF0002.md) | Tool | Expired suppression |

### Levels

Every finding has one of three levels:

| Level | Meaning | Build severity | SARIF level |
|-------|---------|----------------|-------------|
| Violation | Breaks a factor; fix it | warning | `error` |
| Advisory | Likely a problem; check it | info | `warning` |
| Review | Would be a violation if the guessed role is right | info | `note` |

Some rules depend on what a file is for: branching on `IsProduction()` is fine in `Program.cs`
and a violation in domain code. When the file's role comes from `twelvefactor.json` or the
project's `TwelveFactorRole` property, those rules report at full level. When the role is only
a heuristic guess they report Review, unless `profile` is `strict`.

## Using the analyzers

The packages are not on nuget.org yet. Build them locally:

```bash
dotnet pack -c Release -o artifacts
```

Then reference the analyzer from the projects to check (or from `Directory.Build.props`):

```xml
<PackageReference Include="TwelveFactor.Analyzers" Version="0.1.0" PrivateAssets="all" />
```

The package finds the nearest `twelvefactor.json` at or above each project and adds it, along
with the project's `appsettings*.json`, `launchSettings.json`, `local.settings.json`,
`nlog*.config`, `log4net*.config`, `web.config` and `app.config`, as `AdditionalFiles`, so the
file rules run during the build too.

MSBuild properties:

| Property | Effect |
|----------|--------|
| `TwelveFactorRole` | The role of every file in the project: `core`, `adapter`, `host`, `admin`, `test` or `ignore`. Roles in `twelvefactor.json` take precedence. |
| `TwelveFactorConfigFile` | Path to the config file, if it is not the nearest `twelvefactor.json`. |
| `TwelveFactorIncludeSettingsFiles` | Set to `false` to stop adding settings and logging config files as `AdditionalFiles`. |

## Using the CLI

```bash
dotnet tool install --global TwelveFactor.Cli --add-source artifacts
```

```bash
twelvefactor analyze path/to/App.slnx --sarif twelvefactor.sarif
```

The path can be a directory, `.sln`, `.slnx` or `.csproj`; projects must be restored first.
Options:

| Option | Effect |
|--------|--------|
| `--config <file>` | Config file to use (default: nearest `twelvefactor.json` at or above the path, up to the git root) |
| `--format text\|json` | Report format on stdout |
| `--sarif <file>` | Also write SARIF 2.1.0 |
| `--fail-on violation\|advisory\|review\|never` | Exit 1 when a finding is at or above this level (default: `violation`) |
| `--gitleaks auto\|on\|off` | Also run [gitleaks](https://github.com/gitleaks/gitleaks) over non-code files for TF0302 (`auto` uses it when it is on `PATH`) |
| `--no-code` | Skip loading projects and run only the file rules |
| `-v`, `--verbose` | Log progress to stderr |

Exit codes: 0 when nothing reaches `--fail-on`, 1 when something does, 2 for usage or load errors.

Output on the [seeded sample](samples/SeededViolations), abridged:

```text
III Config
  src/Seeded.Core/Payments/PaymentGateway.cs(6,35): Violation TF0301: This string is assigned to 'ApiKey' and looks like a credential; supply it through configuration from the environment instead of source code
  src/Seeded.Web/appsettings.Development.json(3,16): Violation TF0302: 'ConnectionStrings:Primary' contains a 'Password' value; keep secrets out of checked-in files and supply them through environment variables or a secret store
  src/Seeded.Core/Pricing/PricingService.cs(19,25): Violation TF0304: 'IsProduction()' branches on the environment name in core code; express the difference as a configuration value instead
...
Factor                     Violation  Advisory  Review   Rules implemented
I Codebase                         0         0       0   0 of 2
...
III Config                         3         0       0   3 of 7
...
Total                              9         0       0   8 of 52
```

### GitHub code scanning

The job needs `permissions: security-events: write` to upload results.

```yaml
- run: dotnet restore
- run: twelvefactor analyze . --sarif twelvefactor.sarif --fail-on never
- uses: github/codeql-action/upload-sarif@v4
  with:
    sarif_file: twelvefactor.sarif
```

## twelvefactor.json

The config file is optional. Without it everything still runs, and role-dependent rules report
Review. Add [the schema](schema/twelvefactor.schema.json) for completion and validation in the
editor; comments and trailing commas are allowed.

```jsonc
{
  "$schema": "https://raw.githubusercontent.com/julianpryde/dotnet-12-factor-static-analysis/main/schema/twelvefactor.schema.json",
  "profile": "pragmatic",                 // or "strict"
  "apps": [
    { "name": "orders-api",
      "project": "src/Orders.Api/Orders.Api.csproj",
      "processTypes": { "web": "src/Orders.Api/Orders.Api.csproj",
                        "worker": "src/Orders.Worker/Orders.Worker.csproj" } }
  ],
  "roles": {                              // path globs relative to this file
    "core":    ["src/Orders.Domain/**", "src/Orders.Application/**"],
    "adapter": ["src/Orders.Infrastructure.*/**"],
    "host":    ["src/Orders.Api/Program.cs", "src/Orders.Worker/Program.cs"],
    "admin":   ["src/Orders.Migrations/**", "scripts/**"],
    "test":    ["tests/**"],
    "ignore":  ["**/Migrations/*.Designer.cs"]
  },
  "backingServices": [
    { "name": "primary-db", "kind": "sqlserver", "version": "2022",
      "configKey": "ConnectionStrings:Primary",
      "adapters": ["src/Orders.Infrastructure.SqlServer/**"] }
  ],
  "environmentChecks": { "allowedIn": ["host"], "reason": "Developer exception page only" },
  "logging": { "allowStderr": true, "allowedExporters": ["otlp"] },
  "suppressions": [
    { "rule": "TF0304", "path": "src/Orders.Application/Legacy/**",
      "reason": "Removed with the legacy pricing engine",
      "expires": "2027-03-31" }
  ]
}
```

When a path matches several roles, the first of `ignore`, `test`, `host`, `admin`, `adapter`,
`core` wins. Files without a configured role fall back to the project's `TwelveFactorRole`, then
to heuristics: test projects are `test`, `Program.cs`, `Startup.cs` and top-level statements are
`host`.

`apps` and `backingServices` are read and validated now; the rules that use them arrive in later
phases.

### Accepting a finding

Prefer a suppression in `twelvefactor.json`: it needs a reason and an expiry date, the analyzers
and the CLI both honour it, and [TF0002](docs/rules/TF0002.md) reports it once it expires. For a
single line of code, `[SuppressMessage("TwelveFactor", "TF0304", Justification = "...")]` and
`#pragma warning disable TF0304` work as with any analyzer, and `.editorconfig`
(`dotnet_diagnostic.TF0304.severity = none`) turns a code rule off.

## Repository layout

| Path | Contents |
|------|----------|
| `src/TwelveFactor.Analyzers` | Analyzers, config loader, rule catalog and file scanners (`netstandard2.0`) |
| `src/TwelveFactor.Cli` | The `twelvefactor` tool (`net10.0`) |
| `tests/TwelveFactor.Analyzers.Tests` | One passing and one failing sample per rule, plus config and scanner tests |
| `tests/TwelveFactor.Cli.Tests` | CLI tests and the Phase 1 exit test over `samples/SeededViolations` |
| `samples/SeededViolations` | A deliberately non-compliant app; every seeded violation must be found and nothing else |
| `schema/twelvefactor.schema.json` | JSON Schema for the config file |
| `docs/rules` | One page per rule; diagnostics link here |

Build and test with the .NET 10 SDK:

```bash
dotnet test TwelveFactor.slnx
```

The exit test restores the sample solution itself, which needs access to nuget.org.

## License

[MIT](LICENSE)
