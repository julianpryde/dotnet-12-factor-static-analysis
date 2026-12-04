using System.Reflection;
using TwelveFactor.Analyzers.Rules;
using TwelveFactor.Cli.Analysis;
using TwelveFactor.Cli.Reporting;

namespace TwelveFactor.Cli;

public static class Program
{
    public const int ExitOk = 0;
    public const int ExitFindings = 1;
    public const int ExitError = 2;

    public static string Version { get; } =
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    private const string Usage = """
        twelvefactor: flags twelve-factor app violations in .NET solutions.

        Usage:
          twelvefactor analyze [<path>] [options]
          twelvefactor rules [--format text|json]
          twelvefactor --version

        <path> is a directory, .sln, .slnx or .csproj (default: current directory).
        A directory with one solution loads that solution; otherwise every .csproj under it.

        Options for analyze:
          --config <file>       twelvefactor.json to use (default: nearest at or above <path>)
          --format text|json    report format on stdout (default: text)
          --sarif <file>        also write SARIF 2.1.0 for GitHub code scanning
          --fail-on <level>     exit 1 when a finding is at or above: violation (default), advisory, review, never
          --gitleaks <mode>     auto (default: use gitleaks if on PATH), on (require it), off
          --no-code             skip loading projects; run file rules only
          -v, --verbose         log progress to stderr

        Exit codes: 0 no findings at or above --fail-on, 1 findings, 2 usage or load error.
        """;

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            Console.WriteLine(Usage);
            return args.Length == 0 ? ExitError : ExitOk;
        }

        if (args[0] is "--version" or "version")
        {
            Console.WriteLine(Version);
            return ExitOk;
        }

        try
        {
            return args[0] switch
            {
                "analyze" => await AnalyzeAsync(args.Skip(1).ToArray()),
                "rules" => Rules(args.Skip(1).ToArray()),
                _ => throw new AnalysisException($"Unknown command '{args[0]}'. Run 'twelvefactor --help'."),
            };
        }
        catch (AnalysisException ex)
        {
            Console.Error.WriteLine($"twelvefactor: {ex.Message}");
            return ExitError;
        }
    }

    private static async Task<int> AnalyzeAsync(string[] args)
    {
        string? path = null;
        string? config = null;
        string format = "text";
        string? sarif = null;
        RuleLevel? failOn = RuleLevel.Violation;
        var gitleaks = GitleaksMode.Auto;
        bool analyzeCode = true;
        bool verbose = false;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "--config":
                    config = Value(args, ref i);
                    break;
                case "--format":
                    format = Value(args, ref i).ToLowerInvariant();
                    if (format is not ("text" or "json"))
                    {
                        throw new AnalysisException($"Unknown format '{format}'; use text or json.");
                    }

                    break;
                case "--sarif":
                    sarif = Value(args, ref i);
                    break;
                case "--fail-on":
                    failOn = Value(args, ref i).ToLowerInvariant() switch
                    {
                        "violation" => RuleLevel.Violation,
                        "advisory" => RuleLevel.Advisory,
                        "review" => RuleLevel.Review,
                        "never" => null,
                        var other => throw new AnalysisException($"Unknown --fail-on level '{other}'; use violation, advisory, review or never."),
                    };
                    break;
                case "--gitleaks":
                    gitleaks = Value(args, ref i).ToLowerInvariant() switch
                    {
                        "auto" => GitleaksMode.Auto,
                        "on" => GitleaksMode.On,
                        "off" => GitleaksMode.Off,
                        var other => throw new AnalysisException($"Unknown --gitleaks mode '{other}'; use auto, on or off."),
                    };
                    break;
                case "--no-code":
                    analyzeCode = false;
                    break;
                case "-v" or "--verbose":
                    verbose = true;
                    break;
                default:
                    if (arg.StartsWith('-'))
                    {
                        throw new AnalysisException($"Unknown option '{arg}'.");
                    }

                    if (path != null)
                    {
                        throw new AnalysisException("Give one path to analyze.");
                    }

                    path = arg;
                    break;
            }
        }

        var options = new AnalysisOptions
        {
            TargetPath = path ?? ".",
            ConfigPath = config,
            AnalyzeCode = analyzeCode,
            Gitleaks = gitleaks,
            Verbose = verbose,
        };

        AnalysisResult result;
        try
        {
            result = await AnalysisRunner.RunAsync(options);
        }
        catch (Exception ex) when (ex is not AnalysisException and (IOException or InvalidOperationException))
        {
            throw new AnalysisException($"Analysis failed: {ex.Message}");
        }

        if (format == "json")
        {
            using var stdout = Console.OpenStandardOutput();
            JsonReport.Write(result, stdout);
            Console.WriteLine();
        }
        else
        {
            TextReport.Write(result, Console.Out);
        }

        if (sarif != null)
        {
            using var file = File.Create(sarif);
            SarifReport.Write(result, file);
            if (format == "text")
            {
                Console.WriteLine($"SARIF written to {sarif}");
            }
        }

        bool failed = failOn != null && result.Findings.Any(f => f.Level <= failOn.Value);
        return failed ? ExitFindings : ExitOk;
    }

    private static int Rules(string[] args)
    {
        bool json = args.Length == 2 && args[0] == "--format" && args[1] == "json";
        if (!json && args.Length > 0)
        {
            throw new AnalysisException("Usage: twelvefactor rules [--format text|json]");
        }

        if (json)
        {
            var rules = RuleCatalog.All.Select(r => new
            {
                id = r.Id,
                factor = r.Factor.DisplayName,
                title = r.Title,
                level = r.Level.ToString(),
                where = r.Where.ToString(),
                implemented = r.Implemented,
                description = r.Description,
                helpUri = r.HelpUri,
            });
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(rules, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            return ExitOk;
        }

        foreach (var group in RuleCatalog.All.GroupBy(r => r.Factor))
        {
            Console.WriteLine(group.Key.DisplayName);
            foreach (var rule in group)
            {
                string status = rule.Implemented ? "implemented" : "planned";
                Console.WriteLine($"  {rule.Id}  {rule.Title,-36} {rule.Level,-9} {rule.Where,-12} {status}");
            }

            Console.WriteLine();
        }

        return ExitOk;
    }

    private static string Value(string[] args, ref int i)
    {
        if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            throw new AnalysisException($"{args[i]} needs a value.");
        }

        return args[++i];
    }
}
