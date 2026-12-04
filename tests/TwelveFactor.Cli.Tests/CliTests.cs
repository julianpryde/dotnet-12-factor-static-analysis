using System.Text.Json;
using TwelveFactor.Analyzers.Configuration;
using TwelveFactor.Analyzers.Rules;
using TwelveFactor.Cli.Analysis;
using TwelveFactor.Cli.Reporting;

namespace TwelveFactor.Cli.Tests;

public class TargetTests
{
    [Fact]
    public void Finds_nearest_config_and_uses_its_directory_as_root()
    {
        using var temp = new TempDirectory();
        temp.Write(".git/HEAD", "ref: refs/heads/main");
        string config = temp.Write("twelvefactor.json", "{}");
        string project = temp.Write("src/Api/Api.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        var target = Target.Resolve(Path.Combine(temp.Path, "src"), explicitConfig: null);

        Assert.Equal(config, target.ConfigPath);
        Assert.Equal(temp.Path, target.Root);
        Assert.Equal(new[] { project }, target.Projects);
        Assert.Equal("src/Api/Api.csproj", target.RelativePath(project));
    }

    [Fact]
    public void Stops_looking_for_config_at_the_git_root()
    {
        using var temp = new TempDirectory();
        temp.Write("twelvefactor.json", "{}");
        temp.Write("repo/.git/HEAD", "ref: refs/heads/main");
        temp.Write("repo/App.csproj", "<Project />");

        var target = Target.Resolve(Path.Combine(temp.Path, "repo"), explicitConfig: null);

        Assert.Null(target.ConfigPath);
        Assert.Equal(Path.Combine(temp.Path, "repo"), target.Root);
    }

    [Fact]
    public void Prefers_a_single_solution_and_rejects_ambiguity()
    {
        using var temp = new TempDirectory();
        string solution = temp.Write("App.slnx", "<Solution />");
        Assert.Equal(solution, Target.Resolve(temp.Path, null).Solution);

        temp.Write("Other.sln", "");
        Assert.Throws<AnalysisException>(() => Target.Resolve(temp.Path, null));
    }

    [Fact]
    public void Rejects_missing_paths() =>
        Assert.Throws<AnalysisException>(() => Target.Resolve("/does/not/exist", null));
}

public class FileAnalysisTests
{
    [Fact]
    public async Task File_rules_run_without_projects_and_respect_roles_and_suppressions()
    {
        using var temp = new TempDirectory();
        temp.Write("twelvefactor.json", """
            {
              "roles": { "ignore": ["vendor/**"] },
              "suppressions": [
                { "rule": "TF0302", "path": "src/Legacy/**", "reason": "Rotating", "expires": "2030-01-01" },
                { "rule": "TF1101", "path": "src/Old/**", "reason": "Gone soon", "expires": "2020-01-01" }
              ]
            }
            """);
        temp.Write("src/Api/appsettings.json", """{ "Db": { "Password": "Hunter2!x" } }""");
        temp.Write("src/Legacy/appsettings.json", """{ "Db": { "Password": "Hunter2!x" } }""");
        temp.Write("vendor/appsettings.json", """{ "Db": { "Password": "Hunter2!x" } }""");
        temp.Write("tests/Api.Tests/nlog.config", """<nlog><targets><target type="File" name="f" /></targets></nlog>""");
        temp.Write("src/Old/nlog.config", """<nlog><targets><target type="File" name="f" /></targets></nlog>""");

        var result = await AnalysisRunner.RunAsync(new AnalysisOptions
        {
            TargetPath = temp.Path,
            AnalyzeCode = false,
            Gitleaks = GitleaksMode.Off,
            Today = new DateTime(2026, 12, 4),
        });

        Assert.Collection(
            result.Findings,
            f => Assert.Equal(("TF0002", "twelvefactor.json", RuleLevel.Advisory), (f.RuleId, f.Path, f.Level)),
            f => Assert.Equal(("TF0302", "src/Api/appsettings.json", 1), (f.RuleId, f.Path, f.StartLine)),
            f => Assert.Equal(("TF1101", "src/Old/nlog.config"), (f.RuleId, f.Path)));
    }

    [Fact]
    public async Task Invalid_config_is_reported_with_a_location()
    {
        using var temp = new TempDirectory();
        temp.Write("twelvefactor.json", "{\n  \"roles\": { \"domain\": [] }\n}");

        var result = await AnalysisRunner.RunAsync(new AnalysisOptions { TargetPath = temp.Path, AnalyzeCode = false, Gitleaks = GitleaksMode.Off });

        var finding = Assert.Single(result.Findings);
        Assert.Equal("TF0001", finding.RuleId);
        Assert.Equal((2, 14), (finding.StartLine, finding.StartColumn));
    }
}

public class ReportTests
{
    private static AnalysisResult Sample() => new()
    {
        RootDirectory = "/repo",
        ConfigPath = "/repo/twelvefactor.json",
        ProjectsAnalyzed = 1,
        FilesScanned = 2,
        Findings =
        [
            new Finding("TF0304", RuleLevel.Review, "msg one", "src/My App/A.cs", 3, 5, 3, 20, FindingSource.Analyzer),
            new Finding("TF0302", RuleLevel.Violation, "msg two", "src/appsettings.json", 1, 2, 1, 9, FindingSource.Files),
        ],
    };

    [Fact]
    public void Sarif_has_rules_results_and_relative_uris()
    {
        using var stream = new MemoryStream();
        SarifReport.Write(Sample(), stream);
        using var document = JsonDocument.Parse(stream.ToArray());
        var run = document.RootElement.GetProperty("runs")[0];

        Assert.Equal("2.1.0", document.RootElement.GetProperty("version").GetString());
        var rules = run.GetProperty("tool").GetProperty("driver").GetProperty("rules");
        Assert.Equal(RuleCatalog.All.Count(r => r.Implemented), rules.GetArrayLength());
        Assert.Equal("file:///repo/", run.GetProperty("originalUriBaseIds").GetProperty("%SRCROOT%").GetProperty("uri").GetString());

        var first = run.GetProperty("results")[0];
        Assert.Equal("TF0304", first.GetProperty("ruleId").GetString());
        Assert.Equal("note", first.GetProperty("level").GetString());
        var location = first.GetProperty("locations")[0].GetProperty("physicalLocation");
        Assert.Equal("src/My%20App/A.cs", location.GetProperty("artifactLocation").GetProperty("uri").GetString());
        Assert.Equal(3, location.GetProperty("region").GetProperty("startLine").GetInt32());

        int ruleIndex = first.GetProperty("ruleIndex").GetInt32();
        Assert.Equal("TF0304", rules[ruleIndex].GetProperty("id").GetString());
        Assert.Equal("error", run.GetProperty("results")[1].GetProperty("level").GetString());
    }

    [Fact]
    public void Json_report_summarises_levels()
    {
        using var stream = new MemoryStream();
        JsonReport.Write(Sample(), stream);
        using var document = JsonDocument.Parse(stream.ToArray());
        var summary = document.RootElement.GetProperty("summary");
        Assert.Equal(1, summary.GetProperty("violation").GetInt32());
        Assert.Equal(1, summary.GetProperty("review").GetInt32());
        Assert.Equal("III Config", document.RootElement.GetProperty("findings")[0].GetProperty("factor").GetString());
    }

    [Fact]
    public void Text_report_groups_by_factor_and_ends_with_the_caveat()
    {
        var writer = new StringWriter();
        TextReport.Write(Sample(), writer);
        string text = writer.ToString();
        Assert.Contains("III Config", text);
        Assert.Contains("src/appsettings.json(1,2): Violation TF0302: msg two", text);
        Assert.Contains("not that the app is twelve-factor compliant", text);
    }
}

public class GitleaksTests
{
    [Fact]
    public void Maps_gitleaks_findings_to_TF0302_and_skips_code_and_out_of_scope_files()
    {
        using var temp = new TempDirectory();
        string settings = temp.Write("config/settings.yaml", "token: x");
        temp.Write("src/A.cs", "class A {}");
        var target = Target.Resolve(temp.Path, null);
        const string report = """
            [
              { "RuleID": "generic-api-key", "Description": "Generic API Key", "File": "config/settings.yaml", "StartLine": 1, "EndLine": 1, "StartColumn": 8, "EndColumn": 20 },
              { "RuleID": "generic-api-key", "Description": "Generic API Key", "File": "src/A.cs", "StartLine": 1, "EndLine": 1, "StartColumn": 1, "EndColumn": 5 },
              { "RuleID": "generic-api-key", "Description": "Generic API Key", "File": "bin/Debug/app.dll", "StartLine": 1, "EndLine": 1, "StartColumn": 1, "EndColumn": 5 }
            ]
            """;

        var findings = Gitleaks.Parse(report, target, config: null, repositoryFiles: [settings], new AnalysisOptions());

        var finding = Assert.Single(findings);
        Assert.Equal(("TF0302", "config/settings.yaml", 1, 8), (finding.RuleId, finding.Path, finding.StartLine, finding.StartColumn));
        Assert.Equal(FindingSource.Gitleaks, finding.Source);
    }
}

public class AnalyzerDiscoveryTests
{
    [Fact]
    public void Cli_runs_every_analyzer_in_the_assembly()
    {
        var analyzers = CodeAnalysis.CreateAnalyzers();
        var ids = analyzers.SelectMany(a => a.SupportedDiagnostics).Select(d => d.Id).ToHashSet();
        var implemented = RuleCatalog.All.Where(r => r.Implemented).Select(r => r.Id);
        Assert.Empty(implemented.Except(ids));
    }
}
