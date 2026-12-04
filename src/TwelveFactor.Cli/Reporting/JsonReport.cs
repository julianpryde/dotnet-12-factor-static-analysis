using System.Text.Json;
using TwelveFactor.Analyzers.Rules;
using TwelveFactor.Cli.Analysis;

namespace TwelveFactor.Cli.Reporting;

/// <summary>Machine-readable report for scripts and tests.</summary>
public static class JsonReport
{
    public static void Write(AnalysisResult result, Stream output)
    {
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteString("tool", "twelvefactor");
        writer.WriteString("version", Program.Version);
        writer.WriteString("root", result.RootDirectory);
        if (result.ConfigPath != null)
        {
            writer.WriteString("config", result.ConfigPath);
        }
        else
        {
            writer.WriteNull("config");
        }

        writer.WriteNumber("projectsAnalyzed", result.ProjectsAnalyzed);
        writer.WriteNumber("filesScanned", result.FilesScanned);
        writer.WriteBoolean("gitleaks", result.GitleaksRan);

        writer.WriteStartArray("warnings");
        foreach (string warning in result.Warnings)
        {
            writer.WriteStringValue(warning);
        }

        writer.WriteEndArray();

        writer.WriteStartArray("findings");
        foreach (var finding in result.Findings)
        {
            writer.WriteStartObject();
            writer.WriteString("ruleId", finding.RuleId);
            writer.WriteString("title", finding.Rule?.Title);
            writer.WriteString("factor", finding.Factor.DisplayName);
            writer.WriteString("level", finding.Level.ToString());
            writer.WriteString("message", finding.Message);
            writer.WriteString("path", finding.Path);
            writer.WriteNumber("line", finding.StartLine);
            writer.WriteNumber("column", finding.StartColumn);
            writer.WriteNumber("endLine", finding.EndLine);
            writer.WriteNumber("endColumn", finding.EndColumn);
            writer.WriteString("source", finding.Source);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        writer.WriteStartObject("summary");
        foreach (var level in new[] { RuleLevel.Violation, RuleLevel.Advisory, RuleLevel.Review })
        {
            writer.WriteNumber(level.ToString().ToLowerInvariant(), result.Findings.Count(f => f.Level == level));
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.Flush();
    }
}
