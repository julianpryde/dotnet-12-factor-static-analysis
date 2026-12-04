using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Cli.Analysis;

/// <summary>Where a finding came from.</summary>
public static class FindingSource
{
    public const string Analyzer = "analyzer";
    public const string Files = "files";
    public const string Gitleaks = "gitleaks";
    public const string Config = "config";
}

/// <summary>
/// One reported problem. Lines and columns are 1-based. <see cref="Path"/> is relative to the
/// analysis root with forward slashes, or absolute when the file is outside the root.
/// </summary>
public sealed record Finding(
    string RuleId,
    RuleLevel Level,
    string Message,
    string? Path,
    int StartLine,
    int StartColumn,
    int EndLine,
    int EndColumn,
    string Source)
{
    public RuleInfo? Rule => RuleCatalog.Find(RuleId);

    public FactorInfo Factor => Rule?.Factor ?? RuleCatalog.Tool;

    /// <summary>Key used to merge the same finding reported by the analyzer and a file scanner.</summary>
    public (string, string?, int, int) DedupKey => (RuleId, Path, StartLine, StartColumn);
}
