using System.Text.Json;
using TwelveFactor.Analyzers.Rules;
using TwelveFactor.Cli.Analysis;

namespace TwelveFactor.Cli.Reporting;

/// <summary>
/// SARIF 2.1.0, as GitHub code scanning reads it. Paths are relative to %SRCROOT% (the analysis
/// root), which should be the repository root for code scanning to place annotations.
/// Levels: Violation is error, Advisory is warning, Review is note.
/// </summary>
public static class SarifReport
{
    public static void Write(AnalysisResult result, Stream output)
    {
        var rules = RuleCatalog.All.Where(r => r.Implemented).ToList();
        var ruleIndex = rules.Select((r, i) => (r.Id, i)).ToDictionary(x => x.Id, x => x.i);

        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteString("$schema", "https://json.schemastore.org/sarif-2.1.0.json");
        writer.WriteString("version", "2.1.0");
        writer.WriteStartArray("runs");
        writer.WriteStartObject();

        writer.WriteStartObject("tool");
        writer.WriteStartObject("driver");
        writer.WriteString("name", "twelvefactor");
        writer.WriteString("semanticVersion", Program.Version);
        writer.WriteString("informationUri", "https://github.com/julianpryde/dotnet-12-factor-static-analysis");
        writer.WriteStartArray("rules");
        foreach (var rule in rules)
        {
            writer.WriteStartObject();
            writer.WriteString("id", rule.Id);
            writer.WriteString("name", string.Concat(rule.Title.Split(' ', '-', '/').Select(Capitalize)));
            writer.WriteStartObject("shortDescription");
            writer.WriteString("text", rule.Title);
            writer.WriteEndObject();
            writer.WriteStartObject("fullDescription");
            writer.WriteString("text", rule.Description);
            writer.WriteEndObject();
            writer.WriteString("helpUri", rule.HelpUri);
            writer.WriteStartObject("defaultConfiguration");
            writer.WriteString("level", SarifLevel(rule.Level));
            writer.WriteEndObject();
            writer.WriteStartObject("properties");
            writer.WriteStartArray("tags");
            writer.WriteStringValue("twelve-factor");
            if (rule.Factor.Numeral.Length > 0)
            {
                writer.WriteStringValue("factor-" + rule.Factor.Numeral);
            }

            writer.WriteEndArray();
            writer.WriteString("factor", rule.Factor.DisplayName);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteEndObject();

        writer.WriteStartObject("originalUriBaseIds");
        writer.WriteStartObject("%SRCROOT%");
        writer.WriteString("uri", new Uri(EnsureTrailingSlash(result.RootDirectory)).AbsoluteUri);
        writer.WriteEndObject();
        writer.WriteEndObject();

        writer.WriteStartArray("results");
        foreach (var finding in result.Findings)
        {
            writer.WriteStartObject();
            writer.WriteString("ruleId", finding.RuleId);
            if (ruleIndex.TryGetValue(finding.RuleId, out int index))
            {
                writer.WriteNumber("ruleIndex", index);
            }

            writer.WriteString("level", SarifLevel(finding.Level));
            writer.WriteStartObject("message");
            writer.WriteString("text", finding.Message);
            writer.WriteEndObject();

            if (finding.Path != null)
            {
                writer.WriteStartArray("locations");
                writer.WriteStartObject();
                writer.WriteStartObject("physicalLocation");
                writer.WriteStartObject("artifactLocation");
                bool relative = !Path.IsPathRooted(finding.Path);
                writer.WriteString("uri", relative ? EscapeRelative(finding.Path) : new Uri(finding.Path).AbsoluteUri);
                if (relative)
                {
                    writer.WriteString("uriBaseId", "%SRCROOT%");
                }

                writer.WriteEndObject();
                writer.WriteStartObject("region");
                writer.WriteNumber("startLine", finding.StartLine);
                writer.WriteNumber("startColumn", finding.StartColumn);
                writer.WriteNumber("endLine", finding.EndLine);
                writer.WriteNumber("endColumn", finding.EndColumn);
                writer.WriteEndObject();
                writer.WriteEndObject();
                writer.WriteEndObject();
                writer.WriteEndArray();
            }

            writer.WriteStartObject("properties");
            writer.WriteString("twelveFactorLevel", finding.Level.ToString());
            writer.WriteString("factor", finding.Factor.DisplayName);
            writer.WriteString("source", finding.Source);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
    }

    public static string SarifLevel(RuleLevel level) => level switch
    {
        RuleLevel.Violation => "error",
        RuleLevel.Advisory => "warning",
        _ => "note",
    };

    private static string Capitalize(string word) => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word.Substring(1);

    private static string EnsureTrailingSlash(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith('/') ? path : path + Path.DirectorySeparatorChar;

    private static string EscapeRelative(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
}
