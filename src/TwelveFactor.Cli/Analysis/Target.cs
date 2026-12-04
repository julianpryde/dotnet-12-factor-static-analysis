using TwelveFactor.Analyzers.Configuration;

namespace TwelveFactor.Cli.Analysis;

/// <summary>What to analyze: the solution or projects to load, the config file and the root directory.</summary>
public sealed class Target
{
    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "bin", "obj", "node_modules", ".vs", ".idea", "artifacts", "TestResults",
    };

    private Target(string directory, string? solution, IReadOnlyList<string> projects, string? configPath, string root)
    {
        Directory = directory;
        Solution = solution;
        Projects = projects;
        ConfigPath = configPath;
        Root = root;
    }

    /// <summary>The directory the user pointed at, or the directory of the file they pointed at.</summary>
    public string Directory { get; }

    public string? Solution { get; }

    public IReadOnlyList<string> Projects { get; }

    public string? ConfigPath { get; }

    /// <summary>Paths in reports are relative to this: the config's directory, else the git root, else the target directory.</summary>
    public string Root { get; }

    public static Target Resolve(string targetPath, string? explicitConfig)
    {
        string full = Path.GetFullPath(targetPath);
        string directory;
        string? solution = null;
        var projects = new List<string>();

        if (File.Exists(full))
        {
            directory = Path.GetDirectoryName(full)!;
            switch (Path.GetExtension(full).ToLowerInvariant())
            {
                case ".sln" or ".slnx":
                    solution = full;
                    break;
                case ".csproj":
                    projects.Add(full);
                    break;
                default:
                    throw new AnalysisException($"'{targetPath}' is not a directory, .sln, .slnx or .csproj file.");
            }
        }
        else if (System.IO.Directory.Exists(full))
        {
            directory = full;
            var solutions = System.IO.Directory.GetFiles(directory, "*.slnx").Concat(System.IO.Directory.GetFiles(directory, "*.sln")).ToList();
            if (solutions.Count == 1)
            {
                solution = solutions[0];
            }
            else if (solutions.Count > 1)
            {
                throw new AnalysisException($"'{directory}' holds more than one solution; pass the one to analyze: {string.Join(", ", solutions.Select(Path.GetFileName))}");
            }
            else
            {
                projects.AddRange(FindProjects(directory));
            }
        }
        else
        {
            throw new AnalysisException($"'{targetPath}' does not exist.");
        }

        string? config = explicitConfig != null ? Path.GetFullPath(explicitConfig) : FindConfig(directory);
        if (config != null && !File.Exists(config))
        {
            throw new AnalysisException($"Config file '{explicitConfig}' does not exist.");
        }

        string root = config != null ? Path.GetDirectoryName(config)! : FindGitRoot(directory) ?? directory;
        return new Target(directory, solution, projects, config, root);
    }

    public string RelativePath(string fullPath)
    {
        string? relative = Glob.GetRelativePath(Root, fullPath);
        return relative ?? Glob.NormalizePath(fullPath);
    }

    /// <summary>Files under <paramref name="directory"/>, skipping build output and tool folders.</summary>
    public static IEnumerable<string> WalkFiles(string directory)
    {
        var pending = new Stack<string>();
        pending.Push(directory);
        while (pending.Count > 0)
        {
            string current = pending.Pop();
            IEnumerable<string> files;
            IEnumerable<string> subdirectories;
            try
            {
                files = System.IO.Directory.EnumerateFiles(current);
                subdirectories = System.IO.Directory.EnumerateDirectories(current);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var file in files)
            {
                yield return file;
            }

            foreach (var subdirectory in subdirectories)
            {
                if (!SkippedDirectories.Contains(Path.GetFileName(subdirectory)))
                {
                    pending.Push(subdirectory);
                }
            }
        }
    }

    private static IEnumerable<string> FindProjects(string directory) =>
        WalkFiles(directory).Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.Ordinal);

    /// <summary>The nearest twelvefactor.json at or above the directory, stopping at the git root.</summary>
    private static string? FindConfig(string directory)
    {
        for (var current = new DirectoryInfo(directory); current != null; current = current.Parent)
        {
            string candidate = Path.Combine(current.FullName, TwelveFactorConfig.FileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            if (IsGitRoot(current.FullName))
            {
                return null;
            }
        }

        return null;
    }

    private static string? FindGitRoot(string directory)
    {
        for (var current = new DirectoryInfo(directory); current != null; current = current.Parent)
        {
            if (IsGitRoot(current.FullName))
            {
                return current.FullName;
            }
        }

        return null;
    }

    private static bool IsGitRoot(string directory) =>
        System.IO.Directory.Exists(Path.Combine(directory, ".git")) || File.Exists(Path.Combine(directory, ".git"));
}
