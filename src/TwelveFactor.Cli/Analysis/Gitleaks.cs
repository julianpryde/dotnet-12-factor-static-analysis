using System.Diagnostics;
using System.Text.Json;
using TwelveFactor.Analyzers.Configuration;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Cli.Analysis;

/// <summary>
/// Optional TF0302 backend: runs gitleaks over the root and maps its findings to TF0302, so the
/// secret pattern list comes from a maintained tool. Findings in .cs files are left to TF0301,
/// and only files in the repository's file list are reported.
/// </summary>
internal static class Gitleaks
{
    public static string? FindExecutable()
    {
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (path == null)
        {
            return null;
        }

        string[] names = OperatingSystem.IsWindows() ? new[] { "gitleaks.exe" } : new[] { "gitleaks" };
        foreach (string directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string name in names)
            {
                string candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    public static List<Finding> Run(string executable, Target target, TwelveFactorConfig? config, IReadOnlyCollection<string> repositoryFiles, AnalysisOptions options, List<string> warnings)
    {
        string report = Path.Combine(Path.GetTempPath(), $"twelvefactor-gitleaks-{Guid.NewGuid():N}.json");
        try
        {
            // gitleaks 8.19+ has 'dir'; older 8.x releases use 'detect --no-git'.
            bool ok = Invoke(executable, ["dir", target.Root, "--report-format", "json", "--report-path", report, "--redact", "--exit-code", "0", "--no-banner"], warnings)
                || Invoke(executable, ["detect", "--no-git", "--source", target.Root, "--report-format", "json", "--report-path", report, "--redact", "--exit-code", "0", "--no-banner"], warnings);
            if (!ok || !File.Exists(report))
            {
                warnings.Add("gitleaks did not produce a report; only built-in secret patterns were used.");
                return new List<Finding>();
            }

            return Parse(File.ReadAllText(report), target, config, repositoryFiles, options);
        }
        finally
        {
            try
            {
                File.Delete(report);
            }
            catch (IOException)
            {
            }
        }
    }

    internal static List<Finding> Parse(string json, Target target, TwelveFactorConfig? config, IReadOnlyCollection<string> repositoryFiles, AnalysisOptions options)
    {
        var inScope = new HashSet<string>(repositoryFiles.Select(target.RelativePath), StringComparer.OrdinalIgnoreCase);
        var resolver = new RoleResolver(config, null, false, false);
        var findings = new List<Finding>();
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return findings;
        }

        foreach (var leak in document.RootElement.EnumerateArray())
        {
            string? file = leak.TryGetProperty("File", out var f) ? f.GetString() : null;
            if (string.IsNullOrEmpty(file) || file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string full = Path.IsPathRooted(file) ? file : Path.GetFullPath(Path.Combine(target.Root, file));
            string relative = target.RelativePath(full);
            var role = resolver.Resolve(full);
            if (!inScope.Contains(relative) || role.Role == Role.Ignore || config?.IsSuppressed("TF0302", role.RelativePath ?? relative, options.Today) == true)
            {
                continue;
            }

            string rule = leak.TryGetProperty("RuleID", out var r) ? r.GetString() ?? "unknown" : "unknown";
            string description = leak.TryGetProperty("Description", out var d) ? d.GetString() ?? rule : rule;
            int startLine = Int(leak, "StartLine", 1);
            int endLine = Int(leak, "EndLine", startLine);
            int startColumn = Int(leak, "StartColumn", 1);
            int endColumn = Int(leak, "EndColumn", startColumn);
            string message = $"gitleaks rule '{rule}' ({description}) matched this line; keep secrets out of checked-in files and supply them through environment variables or a secret store";
            findings.Add(new Finding("TF0302", RuleLevel.Violation, message, relative, startLine, startColumn, endLine, endColumn, FindingSource.Gitleaks));
        }

        return findings;
    }

    private static int Int(JsonElement element, string name, int fallback) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out int result) && result > 0 ? result : fallback;

    private static bool Invoke(string executable, string[] arguments, List<string> warnings)
    {
        var start = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(start);
            if (process == null)
            {
                return false;
            }

            var stdout = process.StandardOutput.ReadToEndAsync();
            string stderr = process.StandardError.ReadToEnd();
            stdout.Wait();
            process.WaitForExit();
            if (process.ExitCode != 0 && !stderr.Contains("unknown command", StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add($"gitleaks exited with {process.ExitCode}: {stderr.Trim()}");
            }

            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            warnings.Add($"Could not run gitleaks: {ex.Message}");
            return false;
        }
    }
}
