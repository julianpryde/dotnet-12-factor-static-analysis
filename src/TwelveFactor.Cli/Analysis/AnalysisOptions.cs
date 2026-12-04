namespace TwelveFactor.Cli.Analysis;

public enum GitleaksMode
{
    /// <summary>Run gitleaks if it is on PATH.</summary>
    Auto,

    /// <summary>Require gitleaks; fail if it is missing.</summary>
    On,

    Off,
}

public sealed class AnalysisOptions
{
    /// <summary>A directory, .sln, .slnx or .csproj. Defaults to the current directory.</summary>
    public string TargetPath { get; init; } = ".";

    /// <summary>Explicit twelvefactor.json. Defaults to the nearest one at or above the target.</summary>
    public string? ConfigPath { get; init; }

    /// <summary>Load projects and run the Roslyn analyzers. Off means file rules only.</summary>
    public bool AnalyzeCode { get; init; } = true;

    public GitleaksMode Gitleaks { get; init; } = GitleaksMode.Auto;

    /// <summary>Progress and warnings. Defaults to stderr.</summary>
    public TextWriter Log { get; init; } = Console.Error;

    public bool Verbose { get; init; }

    /// <summary>Today's date for suppression expiry; injectable for tests.</summary>
    public DateTime Today { get; init; } = DateTime.UtcNow.Date;
}

public sealed class AnalysisResult
{
    public required string RootDirectory { get; init; }

    public string? ConfigPath { get; init; }

    public required IReadOnlyList<Finding> Findings { get; init; }

    public int ProjectsAnalyzed { get; init; }

    public int FilesScanned { get; init; }

    public bool GitleaksRan { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

/// <summary>A problem with the command line or the target that stops the analysis.</summary>
public sealed class AnalysisException(string message) : Exception(message);
