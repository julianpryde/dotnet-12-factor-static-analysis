using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using TwelveFactor.Analyzers.Configuration;
using TwelveFactor.Analyzers.Files;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Analyzers.Analyzers;

/// <summary>
/// Reports on non-code files the build passes in as AdditionalFiles (the package's .targets adds
/// twelvefactor.json, appsettings*.json, launchSettings.json and logging config files):
/// TF0001 and TF0002 for twelvefactor.json, TF0302 for secrets in settings files and TF1101 for
/// file log sinks in logging config. The CLI runs the same scanners over the whole repository.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FilesAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
        Descriptors.InvalidConfig,
        Descriptors.ExpiredSuppression,
        Descriptors.SecretsInFiles,
        Descriptors.FileLogSinks);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var tf = TwelveFactorContext.Create(start.Options, start.Compilation, start.CancellationToken);
            start.RegisterAdditionalFileAction(ctx => AnalyzeFile(ctx, tf));
        });
    }

    private static void AnalyzeFile(AdditionalFileAnalysisContext context, TwelveFactorContext tf)
    {
        var file = context.AdditionalFile;
        var text = file.GetText(context.CancellationToken);
        if (text == null)
        {
            return;
        }

        if (ReferenceEquals(file, tf.ConfigFile) && tf.Config != null)
        {
            ReportConfigProblems(context, tf, tf.Config, text);
            return;
        }

        var role = tf.GetRole(file.Path);
        if (role.Role == Role.Ignore)
        {
            return;
        }

        var findings = new List<FileFinding>();
        string content = text.ToString();
        findings.AddRange(SecretFileScanner.Scan(file.Path, content));
        if (role.Role != Role.Test)
        {
            findings.AddRange(LoggingConfigScanner.Scan(file.Path, content));
        }

        foreach (var finding in findings)
        {
            var descriptor = finding.RuleId == Descriptors.SecretsInFiles.Id ? Descriptors.SecretsInFiles : Descriptors.FileLogSinks;
            var location = TwelveFactorContext.LocationInFile(file, text, finding.Start, finding.Length);
            tf.Report(context.ReportDiagnostic, descriptor, location, role, finding.Level, finding.MessageArguments.Cast<object?>().ToArray());
        }
    }

    private static void ReportConfigProblems(AdditionalFileAnalysisContext context, TwelveFactorContext tf, TwelveFactorConfig config, Microsoft.CodeAnalysis.Text.SourceText text)
    {
        foreach (var problem in config.Diagnostics)
        {
            var location = TwelveFactorContext.LocationInFile(context.AdditionalFile, text, problem.Start, problem.Length);
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.InvalidConfig, location, problem.Message));
        }

        foreach (var suppression in config.Suppressions.Where(s => s.IsExpired(tf.Today)))
        {
            var location = TwelveFactorContext.LocationInFile(context.AdditionalFile, text, suppression.Start, suppression.Length);
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.ExpiredSuppression,
                location,
                suppression.Rule,
                suppression.Path.Pattern,
                suppression.Expires.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
        }
    }
}
