using System.Diagnostics;
using System.Globalization;
using Microsoft.CodeAnalysis;
using TwelveFactor.Analyzers.Configuration;
using TwelveFactor.Analyzers.Files;
using TwelveFactor.Analyzers.Json;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Cli.Analysis;

/// <summary>
/// Runs the file rules over the repository: TF0302 on settings files and TF1101 on logging
/// config, plus TF0001 and TF0002 for twelvefactor.json itself. Uses git's file list when the
/// root is in a git repository, so ignored files such as .env and bin/ are skipped.
/// </summary>
internal sealed class FileAnalysis
{
    private readonly Target _target;
    private readonly TwelveFactorConfig? _config;
    private readonly AnalysisOptions _options;
    private readonly RoleResolver _roles;

    public FileAnalysis(Target target, TwelveFactorConfig? config, AnalysisOptions options)
    {
        _target = target;
        _config = config;
        _options = options;
        _roles = new RoleResolver(config, projectRole: null, isTestProject: false, looksLikeTestProject: false);
    }

    public int FilesScanned { get; private set; }

    /// <summary>Every file in scope, as full paths.</summary>
    public IReadOnlyList<string> RepositoryFiles { get; private set; } = Array.Empty<string>();

    public List<Finding> Run()
    {
        var findings = new List<Finding>();
        if (_config != null && _target.ConfigPath != null)
        {
            findings.AddRange(ConfigFindings(_config, _target.ConfigPath));
        }

        RepositoryFiles = ListFiles(_target.Root);
        foreach (string file in RepositoryFiles)
        {
            bool settings = FileClassifier.IsSettingsFile(file);
            bool logging = FileClassifier.IsLoggingConfig(file);
            if (!settings && !logging)
            {
                continue;
            }

            var role = _roles.Resolve(file);
            if (role.Role == Role.Ignore)
            {
                continue;
            }

            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch (IOException)
            {
                continue;
            }

            FilesScanned++;
            var fileFindings = new List<FileFinding>(SecretFileScanner.Scan(file, text));
            if (role.Role != Role.Test)
            {
                fileFindings.AddRange(LoggingConfigScanner.Scan(file, text));
            }

            if (fileFindings.Count == 0)
            {
                continue;
            }

            var lines = new LineMap(text);
            string relative = _target.RelativePath(file);
            foreach (var finding in fileFindings)
            {
                if (_config?.IsSuppressed(finding.RuleId, role.RelativePath ?? relative, _options.Today) == true)
                {
                    continue;
                }

                var descriptor = finding.RuleId == Descriptors.SecretsInFiles.Id ? Descriptors.SecretsInFiles : Descriptors.FileLogSinks;
                findings.Add(Create(descriptor, finding.Level, relative, lines, finding.Start, finding.Length, FindingSource.Files, finding.MessageArguments.ToArray<object>()));
            }
        }

        return findings;
    }

    public static Finding Create(DiagnosticDescriptor descriptor, RuleLevel level, string path, LineMap lines, int start, int length, string source, params object[] args)
    {
        var (startLine, startColumn) = lines.GetPosition(start);
        var (endLine, endColumn) = lines.GetPosition(start + length);
        string message = string.Format(CultureInfo.InvariantCulture, descriptor.MessageFormat.ToString(CultureInfo.InvariantCulture), args);
        return new Finding(descriptor.Id, level, message, path, startLine + 1, startColumn + 1, endLine + 1, endColumn + 1, source);
    }

    private IEnumerable<Finding> ConfigFindings(TwelveFactorConfig config, string configPath)
    {
        var lines = new LineMap(File.ReadAllText(configPath));
        string relative = _target.RelativePath(configPath);
        foreach (var problem in config.Diagnostics)
        {
            yield return Create(Descriptors.InvalidConfig, RuleLevel.Violation, relative, lines, problem.Start, problem.Length, FindingSource.Config, problem.Message);
        }

        foreach (var suppression in config.Suppressions.Where(s => s.IsExpired(_options.Today)))
        {
            yield return Create(
                Descriptors.ExpiredSuppression,
                RuleLevel.Advisory,
                relative,
                lines,
                suppression.Start,
                suppression.Length,
                FindingSource.Config,
                suppression.Rule,
                suppression.Path.Pattern,
                suppression.Expires.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Tracked and untracked-but-not-ignored files from git, or a directory walk without git.</summary>
    private static IReadOnlyList<string> ListFiles(string root)
    {
        var fromGit = GitListFiles(root);
        if (fromGit != null)
        {
            return fromGit;
        }

        return Target.WalkFiles(root).ToList();
    }

    private static List<string>? GitListFiles(string root)
    {
        try
        {
            var start = new ProcessStartInfo("git")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                WorkingDirectory = root,
            };
            foreach (string argument in new[] { "ls-files", "-z", "--cached", "--others", "--exclude-standard" })
            {
                start.ArgumentList.Add(argument);
            }

            using var process = Process.Start(start);
            if (process == null)
            {
                return null;
            }

            // Drain stderr concurrently so a full stderr pipe cannot stall git while stdout is read.
            var stderr = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            stderr.Wait();
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                return null;
            }

            return output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => Path.GetFullPath(Path.Combine(root, p)))
                .Where(File.Exists)
                .ToList();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
