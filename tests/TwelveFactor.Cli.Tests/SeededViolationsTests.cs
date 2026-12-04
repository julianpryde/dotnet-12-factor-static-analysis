using System.Diagnostics;
using System.Text.RegularExpressions;
using TwelveFactor.Cli.Analysis;

namespace TwelveFactor.Cli.Tests;

/// <summary>
/// The Phase 1 exit test from the plan: run the tool over samples/SeededViolations and require
/// every seeded violation to be found, and nothing else to be flagged. Each seed is a
/// "SEED: TFxxxx" comment on the line where the finding must start.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SeededViolationsTests : IClassFixture<SeededViolationsTests.RestoredSample>
{
    private static readonly Regex SeedMarker = new(@"SEED:\s*(?<rule>TF\d{4})", RegexOptions.CultureInvariant);

    private readonly RestoredSample _sample;

    public SeededViolationsTests(RestoredSample sample)
    {
        _sample = sample;
    }

    [Fact]
    public void Every_seeded_violation_is_found_and_nothing_else_is_flagged()
    {
        var expected = Seeds().OrderBy(s => s).ToList();
        var actual = _sample.Result.Findings
            .Select(f => $"{f.RuleId} {f.Path}:{f.StartLine}")
            .OrderBy(s => s)
            .ToList();

        Assert.True(expected.Count >= 9, "The sample should seed every Phase 1 rule.");
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Every_implemented_factor_rule_is_seeded()
    {
        var seeded = Seeds().Select(s => s.Split(' ')[0]).ToHashSet();
        var implemented = Analyzers.Rules.RuleCatalog.All
            .Where(r => r.Implemented && r.Factor != Analyzers.Rules.RuleCatalog.Tool)
            .Select(r => r.Id);
        Assert.Empty(implemented.Except(seeded));
    }

    [Fact]
    public void Seeded_findings_are_violations_from_the_expected_sources()
    {
        Assert.All(_sample.Result.Findings, f => Assert.Equal(Analyzers.Rules.RuleLevel.Violation, f.Level));
        Assert.Contains(_sample.Result.Findings, f => f.RuleId == "TF1101" && f.Source == FindingSource.Analyzer);
        Assert.Contains(_sample.Result.Findings, f => f.RuleId == "TF1101" && f.Source == FindingSource.Files);
        Assert.Equal(3, _sample.Result.ProjectsAnalyzed);
        Assert.Empty(_sample.Result.Warnings);
    }

    private static IEnumerable<string> Seeds()
    {
        string root = RepositoryPaths.SeededSample;
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Contains("/bin/") || relative.Contains("/obj/") || relative.EndsWith(".md", StringComparison.Ordinal))
            {
                continue;
            }

            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                foreach (Match match in SeedMarker.Matches(lines[i]))
                {
                    yield return $"{match.Groups["rule"].Value} {relative}:{i + 1}";
                }
            }
        }
    }

    /// <summary>Restores the sample once (MSBuildWorkspace needs package references resolved), then analyzes it.</summary>
    public sealed class RestoredSample
    {
        public RestoredSample()
        {
            Restore();

            Result = AnalysisRunner.RunAsync(new AnalysisOptions
            {
                TargetPath = RepositoryPaths.SeededSample,
                Gitleaks = GitleaksMode.Off,
                Log = TextWriter.Null,
            }).GetAwaiter().GetResult();
        }

        public AnalysisResult Result { get; }

        private static void Restore()
        {
            // Build servers and reused MSBuild nodes outlive the restore and inherit its redirected
            // output pipes, which would leave a synchronous read waiting forever. Turn them off and
            // read the output through events so the wait ends when the restore process does.
            var start = new ProcessStartInfo("dotnet", ["restore", Path.Combine(RepositoryPaths.SeededSample, "SeededViolations.slnx"), "--disable-build-servers"])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
            start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";

            var output = new System.Text.StringBuilder();
            using var restore = new Process { StartInfo = start };
            restore.OutputDataReceived += (_, e) => { lock (output) { output.AppendLine(e.Data); } };
            restore.ErrorDataReceived += (_, e) => { lock (output) { output.AppendLine(e.Data); } };
            restore.Start();
            restore.BeginOutputReadLine();
            restore.BeginErrorReadLine();

            if (!restore.WaitForExit(TimeSpan.FromMinutes(5)))
            {
                restore.Kill(entireProcessTree: true);
                throw new TimeoutException("dotnet restore of the sample did not finish within five minutes.");
            }

            if (restore.ExitCode != 0)
            {
                lock (output)
                {
                    throw new InvalidOperationException("dotnet restore of the sample failed:\n" + output);
                }
            }
        }
    }
}
