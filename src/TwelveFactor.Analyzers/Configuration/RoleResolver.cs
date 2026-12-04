namespace TwelveFactor.Analyzers.Configuration;

/// <summary>
/// Works out a file's role. Order: config globs, the TwelveFactorRole MSBuild property, IsTestProject,
/// then heuristics (test framework references, test project names, Program.cs and Startup.cs).
/// </summary>
public sealed class RoleResolver
{
    private static readonly string[] TestNameSuffixes = { ".Tests", ".Test", ".UnitTests", ".IntegrationTests", ".FunctionalTests", ".Specs" };

    private readonly TwelveFactorConfig? _config;
    private readonly Role? _projectRole;
    private readonly bool _isTestProject;
    private readonly bool _looksLikeTestProject;

    /// <param name="config">The parsed config, if one was found.</param>
    /// <param name="projectRole">Value of the TwelveFactorRole MSBuild property.</param>
    /// <param name="isTestProject">Value of the IsTestProject MSBuild property.</param>
    /// <param name="looksLikeTestProject">True when the project references a test framework or has a test-style name.</param>
    public RoleResolver(TwelveFactorConfig? config, string? projectRole, bool isTestProject, bool looksLikeTestProject)
    {
        _config = config;
        _projectRole = RoleNames.TryParse(projectRole, out var role) ? role : null;
        _isTestProject = isTestProject;
        _looksLikeTestProject = looksLikeTestProject;
    }

    public static bool HasTestProjectName(string? assemblyName)
    {
        if (assemblyName == null)
        {
            return false;
        }

        foreach (var suffix in TestNameSuffixes)
        {
            if (assemblyName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public FileRole Resolve(string filePath, bool hasTopLevelStatements = false)
    {
        string? relative = _config == null ? null : Glob.GetRelativePath(_config.RootDirectory, filePath);

        if (_config != null && relative != null)
        {
            foreach (var roleGlob in _config.Roles)
            {
                if (roleGlob.Glob.IsMatch(relative))
                {
                    return new FileRole(roleGlob.Role, RoleSource.Config, relative);
                }
            }
        }

        string normalized = Glob.NormalizePath(filePath);
        if (normalized.IndexOf("/obj/", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return new FileRole(Role.Ignore, RoleSource.Heuristic, relative);
        }

        if (_projectRole.HasValue)
        {
            return new FileRole(_projectRole.Value, RoleSource.ProjectProperty, relative);
        }

        if (_isTestProject)
        {
            return new FileRole(Role.Test, RoleSource.ProjectProperty, relative);
        }

        if (_looksLikeTestProject || (relative != null && HasTestDirectory(relative)))
        {
            return new FileRole(Role.Test, RoleSource.Heuristic, relative);
        }

        string fileName = normalized.Substring(normalized.LastIndexOf('/') + 1);
        if (hasTopLevelStatements
            || string.Equals(fileName, "Program.cs", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "Startup.cs", StringComparison.OrdinalIgnoreCase))
        {
            return new FileRole(Role.Host, RoleSource.Heuristic, relative);
        }

        return new FileRole(Role.Unknown, RoleSource.None, relative);
    }

    private static bool HasTestDirectory(string relativePath)
    {
        string[] segments = relativePath.Split('/');
        for (int i = 0; i < segments.Length - 1; i++)
        {
            if (string.Equals(segments[i], "test", StringComparison.OrdinalIgnoreCase)
                || string.Equals(segments[i], "tests", StringComparison.OrdinalIgnoreCase)
                || HasTestProjectName(segments[i]))
            {
                return true;
            }
        }

        return false;
    }
}
