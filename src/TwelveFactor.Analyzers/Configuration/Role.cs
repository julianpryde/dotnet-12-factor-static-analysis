namespace TwelveFactor.Analyzers.Configuration;

/// <summary>What part of the system a file belongs to. Most rules are scoped by role.</summary>
public enum Role
{
    /// <summary>No configured role and no heuristic matched.</summary>
    Unknown,

    /// <summary>Domain and application logic that should not know about platforms or environments.</summary>
    Core,

    /// <summary>Code that wraps a backing service or platform SDK behind an abstraction.</summary>
    Adapter,

    /// <summary>Composition roots such as Program.cs, where wiring per environment is acceptable.</summary>
    Host,

    /// <summary>One-off admin processes: migrations, scripts, maintenance tools.</summary>
    Admin,

    /// <summary>Test code.</summary>
    Test,

    /// <summary>Files the tool must not report on.</summary>
    Ignore,
}

/// <summary>Where a file's role came from. Only human-supplied roles produce Violation for role-dependent rules.</summary>
public enum RoleSource
{
    None,

    /// <summary>A glob in twelvefactor.json.</summary>
    Config,

    /// <summary>An MSBuild property: TwelveFactorRole, or IsTestProject.</summary>
    ProjectProperty,

    /// <summary>A guess: file name, test framework reference, or project name.</summary>
    Heuristic,
}

public readonly struct FileRole
{
    public FileRole(Role role, RoleSource source, string? relativePath)
    {
        Role = role;
        Source = source;
        RelativePath = relativePath;
    }

    public Role Role { get; }

    public RoleSource Source { get; }

    /// <summary>Path relative to the config root, with forward slashes; null without a config or outside its root.</summary>
    public string? RelativePath { get; }

    public bool IsExplicit => Source == RoleSource.Config || Source == RoleSource.ProjectProperty;

    public static string Describe(Role role) => role == Role.Unknown ? "unclassified" : role.ToString().ToLowerInvariant();
}

public static class RoleNames
{
    public static bool TryParse(string? text, out Role role)
    {
        switch (text?.Trim().ToLowerInvariant())
        {
            case "core": role = Role.Core; return true;
            case "adapter": role = Role.Adapter; return true;
            case "host": role = Role.Host; return true;
            case "admin": role = Role.Admin; return true;
            case "test": role = Role.Test; return true;
            case "ignore": role = Role.Ignore; return true;
            default: role = Role.Unknown; return false;
        }
    }
}
