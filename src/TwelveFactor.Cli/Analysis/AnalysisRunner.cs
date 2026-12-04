using TwelveFactor.Analyzers.Configuration;

namespace TwelveFactor.Cli.Analysis;

/// <summary>Runs code rules, file rules and (optionally) gitleaks, then merges and sorts the findings.</summary>
public static class AnalysisRunner
{
    public static async Task<AnalysisResult> RunAsync(AnalysisOptions options, CancellationToken cancellationToken = default)
    {
        var target = Target.Resolve(options.TargetPath, options.ConfigPath);
        var warnings = new List<string>();
        TwelveFactorConfig? config = target.ConfigPath != null ? ConfigLoader.Load(File.ReadAllText(target.ConfigPath), target.ConfigPath) : null;

        var files = new FileAnalysis(target, config, options);
        var findings = files.Run();

        int projects = 0;
        if (options.AnalyzeCode)
        {
            var code = new CodeAnalysis(target, options, warnings);
            findings.AddRange(await code.RunAsync(cancellationToken));
            projects = code.ProjectsAnalyzed;
        }

        bool gitleaksRan = false;
        if (options.Gitleaks != GitleaksMode.Off)
        {
            string? executable = Gitleaks.FindExecutable();
            if (executable != null)
            {
                findings.AddRange(Gitleaks.Run(executable, target, config, files.RepositoryFiles, options, warnings));
                gitleaksRan = true;
            }
            else if (options.Gitleaks == GitleaksMode.On)
            {
                throw new AnalysisException("--gitleaks on was given but gitleaks is not on PATH.");
            }
        }

        var merged = findings
            .GroupBy(f => f.DedupKey)
            .Select(g => g.OrderBy(f => SourceRank(f.Source)).First())
            .OrderBy(f => f.Factor.Number)
            .ThenBy(f => f.RuleId, StringComparer.Ordinal)
            .ThenBy(f => f.Path, StringComparer.Ordinal)
            .ThenBy(f => f.StartLine)
            .ThenBy(f => f.StartColumn)
            .ToList();

        return new AnalysisResult
        {
            RootDirectory = target.Root,
            ConfigPath = target.ConfigPath,
            Findings = merged,
            ProjectsAnalyzed = projects,
            FilesScanned = files.FilesScanned,
            GitleaksRan = gitleaksRan,
            Warnings = warnings.Distinct().ToList(),
        };
    }

    /// <summary>Prefer the analyzer's wording when the analyzer and a scanner report the same spot.</summary>
    private static int SourceRank(string source) => source switch
    {
        FindingSource.Analyzer => 0,
        FindingSource.Config => 1,
        FindingSource.Files => 2,
        _ => 3,
    };
}
