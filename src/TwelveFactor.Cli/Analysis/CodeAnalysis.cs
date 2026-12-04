using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.MSBuild;
using Microsoft.CodeAnalysis.Text;
using TwelveFactor.Analyzers.Analyzers;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Cli.Analysis;

/// <summary>
/// Loads the solution or projects with MSBuildWorkspace and runs the TwelveFactor analyzers on
/// each C# project. The analyzers find twelvefactor.json among the AdditionalFiles, so it is added
/// to every project here whether or not the project references the analyzer package.
/// </summary>
internal sealed class CodeAnalysis
{
    private readonly Target _target;
    private readonly AnalysisOptions _options;
    private readonly List<string> _warnings;

    public CodeAnalysis(Target target, AnalysisOptions options, List<string> warnings)
    {
        _target = target;
        _options = options;
        _warnings = warnings;
    }

    public int ProjectsAnalyzed { get; private set; }

    public static ImmutableArray<DiagnosticAnalyzer> CreateAnalyzers() =>
        typeof(SecretsInCodeAnalyzer).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(DiagnosticAnalyzer).IsAssignableFrom(t) && t.GetCustomAttribute<DiagnosticAnalyzerAttribute>() != null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => (DiagnosticAnalyzer)Activator.CreateInstance(t)!)
            .ToImmutableArray();

    public async Task<List<Finding>> RunAsync(CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        if (_target.Solution == null && _target.Projects.Count == 0)
        {
            _warnings.Add("No solution or C# project found; only file rules ran.");
            return findings;
        }

        using var workspace = MSBuildWorkspace.Create();
        workspace.RegisterWorkspaceFailedHandler(e =>
        {
            if (e.Diagnostic.Kind == WorkspaceDiagnosticKind.Failure)
            {
                _warnings.Add("Project load: " + e.Diagnostic.Message);
            }
        });

        if (_target.Solution != null)
        {
            Log($"Loading {_target.RelativePath(_target.Solution)}");
            await workspace.OpenSolutionAsync(_target.Solution, cancellationToken: cancellationToken);
        }
        else
        {
            foreach (string project in _target.Projects)
            {
                if (workspace.CurrentSolution.Projects.Any(p => SamePath(p.FilePath, project)))
                {
                    continue;
                }

                Log($"Loading {_target.RelativePath(project)}");
                await workspace.OpenProjectAsync(project, cancellationToken: cancellationToken);
            }
        }

        var analyzers = CreateAnalyzers();
        var configText = _target.ConfigPath != null ? new FileAdditionalText(_target.ConfigPath) : null;

        foreach (var project in workspace.CurrentSolution.Projects.Where(p => p.Language == LanguageNames.CSharp))
        {
            cancellationToken.ThrowIfCancellationRequested();
            WarnIfNotRestored(project);
            var compilation = await project.GetCompilationAsync(cancellationToken);
            if (compilation == null)
            {
                continue;
            }

            Log($"Analyzing {project.Name}");
            var additionalFiles = project.AnalyzerOptions.AdditionalFiles;
            if (configText != null && !additionalFiles.Any(f => SamePath(f.Path, configText.Path)))
            {
                additionalFiles = additionalFiles.Add(configText);
            }

            var analyzerOptions = new AnalyzerOptions(additionalFiles, project.AnalyzerOptions.AnalyzerConfigOptionsProvider);
            var withAnalyzers = compilation.WithAnalyzers(analyzers, new CompilationWithAnalyzersOptions(
                analyzerOptions,
                onAnalyzerException: (ex, analyzer, _) => _warnings.Add($"{analyzer.GetType().Name} failed on {project.Name}: {ex.Message}"),
                concurrentAnalysis: true,
                logAnalyzerExecutionTime: false,
                reportSuppressedDiagnostics: false));

            var diagnostics = await withAnalyzers.GetAnalyzerDiagnosticsAsync(cancellationToken);
            foreach (var diagnostic in diagnostics)
            {
                if (ToFinding(diagnostic) is { } finding)
                {
                    findings.Add(finding);
                }
            }

            ProjectsAnalyzed++;
        }

        return findings;
    }

    private Finding? ToFinding(Diagnostic diagnostic)
    {
        if (!diagnostic.Id.StartsWith("TF", StringComparison.Ordinal) || diagnostic.IsSuppressed || diagnostic.Severity == DiagnosticSeverity.Hidden)
        {
            if (diagnostic.Id.StartsWith("AD", StringComparison.Ordinal))
            {
                _warnings.Add(diagnostic.GetMessage());
            }

            return null;
        }

        var level = diagnostic.Properties.TryGetValue(Descriptors.LevelProperty, out string? text) && Enum.TryParse(text, out RuleLevel parsed)
            ? parsed
            : RuleCatalog.Find(diagnostic.Id)?.Level ?? RuleLevel.Violation;

        var span = diagnostic.Location.GetLineSpan();
        string? path = span.IsValid && !string.IsNullOrEmpty(span.Path) ? _target.RelativePath(span.Path) : null;
        return new Finding(
            diagnostic.Id,
            level,
            diagnostic.GetMessage(),
            path,
            span.StartLinePosition.Line + 1,
            span.StartLinePosition.Character + 1,
            span.EndLinePosition.Line + 1,
            span.EndLinePosition.Character + 1,
            FindingSource.Analyzer);
    }

    private void WarnIfNotRestored(Project project)
    {
        if (project.FilePath == null)
        {
            return;
        }

        string assets = Path.Combine(Path.GetDirectoryName(project.FilePath)!, "obj", "project.assets.json");
        if (!File.Exists(assets))
        {
            _warnings.Add($"{project.Name} has not been restored, so package types are unresolved and some rules cannot see them. Run 'dotnet restore' first.");
        }
    }

    private void Log(string message)
    {
        if (_options.Verbose)
        {
            _options.Log.WriteLine(message);
        }
    }

    private static bool SamePath(string? a, string? b) =>
        a != null && b != null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private sealed class FileAdditionalText(string path) : AdditionalText
    {
        private readonly Lazy<SourceText> _text = new(() => SourceText.From(File.ReadAllText(path)));

        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => _text.Value;
    }
}
