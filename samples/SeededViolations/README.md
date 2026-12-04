# SeededViolations

A deliberately non-compliant ASP.NET Core app for dogfooding the analyzer. Every Phase 1 rule
has exactly one seeded violation, marked with a `SEED: <rule>` comment on the line where the
finding should be reported (TF1101 is seeded twice: once in code, once in `nlog.config`). The
rest of the code is compliant on purpose and must not be flagged.

The exit test for Phase 1 (`tests/TwelveFactor.Cli.Tests/SeededViolationsTests.cs`) runs the CLI
here and requires every seeded violation to be found and nothing else to be flagged.

```bash
dotnet restore samples/SeededViolations/SeededViolations.slnx
dotnet run --project src/TwelveFactor.Cli -- analyze samples/SeededViolations
```

| Rule | Where |
|------|-------|
| TF0301 Secrets in code | `src/Seeded.Core/Payments/PaymentGateway.cs` |
| TF0302 Secrets in checked-in files | `src/Seeded.Web/appsettings.Development.json` |
| TF0304 Branching on environment name | `src/Seeded.Core/Pricing/PricingService.cs` (and a suppressed one in `Diagnostics/`) |
| TF0401 Hardcoded locators | `src/Seeded.Infrastructure/Email/SmtpEmailSender.cs` |
| TF0605 Data Protection keys not shared | `src/Seeded.Web/Program.cs` |
| TF0701 Hardcoded listen address | `src/Seeded.Web/Program.cs` |
| TF0801 PID files and daemonizing | `src/Seeded.Web/Hosting/PidFile.cs` |
| TF1101 File log sinks | `src/Seeded.Web/Program.cs` and `src/Seeded.Web/nlog.config` |
