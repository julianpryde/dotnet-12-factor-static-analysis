namespace TwelveFactor.Analyzers.Configuration;

public enum Profile
{
    /// <summary>Files with no human-supplied role get Review instead of Violation from role-dependent rules.</summary>
    Pragmatic,

    /// <summary>Role-dependent rules report Violation even where the role is a guess or unknown.</summary>
    Strict,
}

/// <summary>A problem in twelvefactor.json, with the span of the offending text.</summary>
public sealed class ConfigDiagnostic
{
    public ConfigDiagnostic(string message, int start, int length)
    {
        Message = message;
        Start = start;
        Length = length;
    }

    public string Message { get; }

    public int Start { get; }

    public int Length { get; }
}

public sealed class AppDefinition
{
    public AppDefinition(string name, string? project, IReadOnlyDictionary<string, string> processTypes)
    {
        Name = name;
        Project = project;
        ProcessTypes = processTypes;
    }

    public string Name { get; }

    public string? Project { get; }

    /// <summary>Process type name (web, worker, admin) to project path or name.</summary>
    public IReadOnlyDictionary<string, string> ProcessTypes { get; }
}

public sealed class BackingServiceDefinition
{
    public BackingServiceDefinition(string name, string? kind, string? version, string? configKey, IReadOnlyList<string> coreMayUse, IReadOnlyList<Glob> adapters)
    {
        Name = name;
        Kind = kind;
        Version = version;
        ConfigKey = configKey;
        CoreMayUse = coreMayUse;
        Adapters = adapters;
    }

    public string Name { get; }

    public string? Kind { get; }

    public string? Version { get; }

    public string? ConfigKey { get; }

    /// <summary>Fully qualified abstractions core code may depend on.</summary>
    public IReadOnlyList<string> CoreMayUse { get; }

    /// <summary>Paths allowed to use the vendor SDK.</summary>
    public IReadOnlyList<Glob> Adapters { get; }
}

public sealed class RoleGlob
{
    public RoleGlob(Role role, Glob glob)
    {
        Role = role;
        Glob = glob;
    }

    public Role Role { get; }

    public Glob Glob { get; }
}

/// <summary>An exception to a rule for a set of paths, with a reason and a date by which it must be reviewed.</summary>
public sealed class SuppressionDefinition
{
    public SuppressionDefinition(string rule, Glob path, string reason, DateTime expires, int start, int length)
    {
        Rule = rule;
        Path = path;
        Reason = reason;
        Expires = expires;
        Start = start;
        Length = length;
    }

    /// <summary>A rule ID such as TF0304, or <c>*</c> for every rule.</summary>
    public string Rule { get; }

    public Glob Path { get; }

    public string Reason { get; }

    /// <summary>The last day the suppression applies.</summary>
    public DateTime Expires { get; }

    public int Start { get; }

    public int Length { get; }

    public bool IsExpired(DateTime today) => today.Date > Expires.Date;

    public bool Matches(string ruleId, string relativePath) =>
        (Rule == "*" || string.Equals(Rule, ruleId, StringComparison.OrdinalIgnoreCase)) && Path.IsMatch(relativePath);
}

/// <summary>The human-supplied twelvefactor.json, parsed and validated.</summary>
public sealed class TwelveFactorConfig
{
    public const string FileName = "twelvefactor.json";

    internal TwelveFactorConfig(
        string filePath,
        string rootDirectory,
        Profile profile,
        IReadOnlyList<AppDefinition> apps,
        IReadOnlyList<RoleGlob> roles,
        IReadOnlyList<BackingServiceDefinition> backingServices,
        IReadOnlyList<Role> environmentChecksAllowedIn,
        string? environmentChecksReason,
        bool allowStderr,
        IReadOnlyList<string> allowedExporters,
        IReadOnlyList<string> allowedIpc,
        IReadOnlyList<SuppressionDefinition> suppressions,
        IReadOnlyList<ConfigDiagnostic> diagnostics)
    {
        FilePath = filePath;
        RootDirectory = rootDirectory;
        Profile = profile;
        Apps = apps;
        Roles = roles;
        BackingServices = backingServices;
        EnvironmentChecksAllowedIn = environmentChecksAllowedIn;
        EnvironmentChecksReason = environmentChecksReason;
        AllowStderr = allowStderr;
        AllowedExporters = allowedExporters;
        AllowedIpc = allowedIpc;
        Suppressions = suppressions;
        Diagnostics = diagnostics;
    }

    public string FilePath { get; }

    /// <summary>The directory holding the config file, with forward slashes and a trailing slash. Role globs are relative to it.</summary>
    public string RootDirectory { get; }

    public Profile Profile { get; }

    public IReadOnlyList<AppDefinition> Apps { get; }

    /// <summary>Role globs, ordered so the first match wins: ignore, test, host, admin, adapter, core.</summary>
    public IReadOnlyList<RoleGlob> Roles { get; }

    public IReadOnlyList<BackingServiceDefinition> BackingServices { get; }

    /// <summary>Roles where IsDevelopment() and friends are allowed. Defaults to host.</summary>
    public IReadOnlyList<Role> EnvironmentChecksAllowedIn { get; }

    public string? EnvironmentChecksReason { get; }

    public bool AllowStderr { get; }

    public IReadOnlyList<string> AllowedExporters { get; }

    public IReadOnlyList<string> AllowedIpc { get; }

    public IReadOnlyList<SuppressionDefinition> Suppressions { get; }

    public IReadOnlyList<ConfigDiagnostic> Diagnostics { get; }

    /// <summary>True when an unexpired suppression covers this rule and path.</summary>
    public bool IsSuppressed(string ruleId, string? relativePath, DateTime today)
    {
        if (relativePath == null)
        {
            return false;
        }

        foreach (var suppression in Suppressions)
        {
            if (!suppression.IsExpired(today) && suppression.Matches(ruleId, relativePath))
            {
                return true;
            }
        }

        return false;
    }
}
