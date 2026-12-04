using Microsoft.CodeAnalysis;

namespace TwelveFactor.Analyzers.Rules;

/// <summary>
/// Diagnostic descriptors for the implemented rules. Titles, descriptions and help links come from
/// <see cref="RuleCatalog"/>. Default severities: Violation is a warning, Advisory and Review are
/// info. Rules may report a lower effective severity (see the "level" diagnostic property), and
/// .editorconfig settings such as <c>dotnet_diagnostic.TF0304.severity = error</c> override both.
/// </summary>
public static class Descriptors
{
    public const string Category = "TwelveFactor";

    /// <summary>Diagnostic property holding the twelve-factor level: Violation, Advisory or Review.</summary>
    public const string LevelProperty = "level";

    /// <summary>Diagnostic property holding the file's role.</summary>
    public const string RoleProperty = "role";

    public static readonly DiagnosticDescriptor InvalidConfig = new(
        "TF0001",
        Title("TF0001"),
        "{0}",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description("TF0001"),
        helpLinkUri: Help("TF0001"),
        customTags: Tags("TF0001"));

    public static readonly DiagnosticDescriptor ExpiredSuppression = new(
        "TF0002",
        Title("TF0002"),
        "The suppression of {0} for '{1}' expired on {2}; review it and either fix the findings or set a new date",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: Description("TF0002"),
        helpLinkUri: Help("TF0002"),
        customTags: Tags("TF0002"));

    public static readonly DiagnosticDescriptor SecretsInCode = new(
        "TF0301",
        Title("TF0301"),
        "This string {0}; supply it through configuration from the environment instead of source code",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description("TF0301"),
        helpLinkUri: Help("TF0301"),
        customTags: Tags("TF0301"));

    public static readonly DiagnosticDescriptor SecretsInFiles = new(
        "TF0302",
        Title("TF0302"),
        "'{0}' {1}; keep secrets out of checked-in files and supply them through environment variables or a secret store",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description("TF0302"),
        helpLinkUri: Help("TF0302"),
        customTags: Tags("TF0302"));

    public static readonly DiagnosticDescriptor EnvironmentBranching = new(
        "TF0304",
        Title("TF0304"),
        "'{0}' branches on the environment name in {1} code; express the difference as a configuration value instead",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description("TF0304"),
        helpLinkUri: Help("TF0304"),
        customTags: Tags("TF0304"));

    public static readonly DiagnosticDescriptor HardcodedLocator = new(
        "TF0401",
        Title("TF0401"),
        "{0} receives a hardcoded {1} locator; read it from configuration so each deploy can attach a different resource",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description("TF0401"),
        helpLinkUri: Help("TF0401"),
        customTags: Tags("TF0401"));

    public static readonly DiagnosticDescriptor DataProtectionKeys = new(
        "TF0605",
        Title("TF0605"),
        "{0}, but no PersistKeysTo* call stores the key ring where every instance can read it; each process will reject the others' cookies and tokens",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description("TF0605"),
        helpLinkUri: Help("TF0605"),
        customTags: Tags("TF0605", WellKnownDiagnosticTags.CompilationEnd));

    public static readonly DiagnosticDescriptor HardcodedListenAddress = new(
        "TF0701",
        Title("TF0701"),
        "{0} hardcodes the listen address; take it from ASPNETCORE_URLS, ASPNETCORE_HTTP_PORTS or a PORT environment variable",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description("TF0701"),
        helpLinkUri: Help("TF0701"),
        customTags: Tags("TF0701"));

    public static readonly DiagnosticDescriptor PidFiles = new(
        "TF0801",
        Title("TF0801"),
        "{0}; leave process lifecycle to the process manager instead of writing PID files or daemonizing",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description("TF0801"),
        helpLinkUri: Help("TF0801"),
        customTags: Tags("TF0801"));

    public static readonly DiagnosticDescriptor FileLogSinks = new(
        "TF1101",
        Title("TF1101"),
        "{0}; write the log stream unbuffered to stdout and let the execution environment route and store it",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description("TF1101"),
        helpLinkUri: Help("TF1101"),
        customTags: Tags("TF1101"));

    public static DiagnosticSeverity SeverityFor(RuleLevel level) =>
        level == RuleLevel.Violation ? DiagnosticSeverity.Warning : DiagnosticSeverity.Info;

    private static string Title(string id) => RuleCatalog.Get(id).Title;

    private static string Description(string id) => RuleCatalog.Get(id).Description;

    private static string Help(string id) => RuleCatalog.Get(id).HelpUri;

    private static string[] Tags(string id, params string[] extra)
    {
        var rule = RuleCatalog.Get(id);
        var tags = new List<string> { "TwelveFactor", rule.Factor.Numeral.Length == 0 ? "Tool" : "Factor" + rule.Factor.Numeral };
        tags.AddRange(extra);
        return tags.ToArray();
    }
}
