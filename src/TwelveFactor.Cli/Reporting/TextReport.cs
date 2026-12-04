using TwelveFactor.Analyzers.Rules;
using TwelveFactor.Cli.Analysis;

namespace TwelveFactor.Cli.Reporting;

/// <summary>Human-readable report: findings grouped by factor, then a per-factor summary.</summary>
public static class TextReport
{
    public static void Write(AnalysisResult result, TextWriter output)
    {
        output.WriteLine($"twelvefactor {Program.Version}");
        output.WriteLine($"Root:     {result.RootDirectory}");
        output.WriteLine(result.ConfigPath != null
            ? $"Config:   {Path.GetFileName(result.ConfigPath)}"
            : "Config:   none found. Role-dependent rules report Review; add twelvefactor.json to get Violations.");
        output.WriteLine($"Code:     {result.ProjectsAnalyzed} project(s) analyzed");
        output.WriteLine($"Files:    {result.FilesScanned} settings and logging file(s) scanned");
        output.WriteLine($"Secrets:  {(result.GitleaksRan ? "built-in patterns and gitleaks" : "built-in patterns (install gitleaks for more)")}");

        foreach (string warning in result.Warnings)
        {
            output.WriteLine($"Warning:  {warning}");
        }

        foreach (var group in result.Findings.GroupBy(f => f.Factor).OrderBy(g => g.Key.Number))
        {
            output.WriteLine();
            output.WriteLine(group.Key.DisplayName);
            foreach (var finding in group)
            {
                string location = finding.Path == null ? "(no location)" : $"{finding.Path}({finding.StartLine},{finding.StartColumn})";
                output.WriteLine($"  {location}: {finding.Level} {finding.RuleId}: {finding.Message}");
            }
        }

        output.WriteLine();
        WriteSummary(result, output);
        output.WriteLine();
        output.WriteLine("A clean report means no known patterns were found, not that the app is twelve-factor compliant.");
    }

    private static void WriteSummary(AnalysisResult result, TextWriter output)
    {
        const string format = "{0,-26} {1,9} {2,9} {3,7}   {4}";
        output.WriteLine(string.Format(format, "Factor", "Violation", "Advisory", "Review", "Rules implemented"));
        var factors = new List<FactorInfo>(RuleCatalog.Factors);
        if (result.Findings.Any(f => f.Factor == RuleCatalog.Tool))
        {
            factors.Insert(0, RuleCatalog.Tool);
        }

        foreach (var factor in factors)
        {
            var rules = RuleCatalog.All.Where(r => r.Factor == factor).ToList();
            var findings = result.Findings.Where(f => f.Factor == factor).ToList();
            output.WriteLine(string.Format(
                format,
                factor.DisplayName,
                findings.Count(f => f.Level == RuleLevel.Violation),
                findings.Count(f => f.Level == RuleLevel.Advisory),
                findings.Count(f => f.Level == RuleLevel.Review),
                $"{rules.Count(r => r.Implemented)} of {rules.Count}"));
        }

        var factorRules = RuleCatalog.All.Where(r => r.Factor != RuleCatalog.Tool).ToList();
        output.WriteLine(string.Format(
            format,
            "Total",
            result.Findings.Count(f => f.Level == RuleLevel.Violation),
            result.Findings.Count(f => f.Level == RuleLevel.Advisory),
            result.Findings.Count(f => f.Level == RuleLevel.Review),
            $"{factorRules.Count(r => r.Implemented)} of {factorRules.Count}"));
    }
}
