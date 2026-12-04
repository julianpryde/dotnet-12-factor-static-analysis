using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using TwelveFactor.Analyzers.Configuration;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Analyzers.Analyzers;

/// <summary>
/// Per-compilation state every analyzer shares: the parsed twelvefactor.json (found among the
/// AdditionalFiles), project properties, role resolution and suppression-aware reporting.
/// </summary>
internal sealed class TwelveFactorContext
{
    private const string ConfigFileProperty = "build_property.TwelveFactorConfigFile";
    private const string RoleProperty = "build_property.TwelveFactorRole";
    private const string IsTestProjectProperty = "build_property.IsTestProject";

    private static readonly ConditionalWeakTable<AdditionalText, TwelveFactorConfig> ConfigCache = new();

    private static readonly string[] TestFrameworkAssemblies =
    {
        "xunit.core", "xunit.v3.core", "nunit.framework", "Microsoft.VisualStudio.TestPlatform.TestFramework", "MSTest.TestFramework", "TUnit.Core",
    };

    private readonly RoleResolver _roles;
    private readonly ConcurrentDictionary<SyntaxTree, FileRole> _treeRoles = new();

    private TwelveFactorContext(TwelveFactorConfig? config, AdditionalText? configFile, RoleResolver roles, DateTime today)
    {
        Config = config;
        ConfigFile = configFile;
        _roles = roles;
        Today = today;
    }

    public TwelveFactorConfig? Config { get; }

    public AdditionalText? ConfigFile { get; }

    public DateTime Today { get; }

    public static TwelveFactorContext Create(AnalyzerOptions options, Compilation compilation, CancellationToken cancellationToken)
    {
        var global = options.AnalyzerConfigOptionsProvider.GlobalOptions;
        global.TryGetValue(ConfigFileProperty, out string? configPath);
        global.TryGetValue(RoleProperty, out string? projectRole);
        global.TryGetValue(IsTestProjectProperty, out string? isTestProject);

        var configFile = FindConfigFile(options.AdditionalFiles, configPath);
        TwelveFactorConfig? config = null;
        if (configFile != null)
        {
            config = ConfigCache.GetValue(configFile, file =>
                ConfigLoader.Load(file.GetText(cancellationToken)?.ToString() ?? string.Empty, file.Path));
        }

        bool looksLikeTests = RoleResolver.HasTestProjectName(compilation.AssemblyName)
            || compilation.ReferencedAssemblyNames.Any(a => TestFrameworkAssemblies.Contains(a.Name, StringComparer.OrdinalIgnoreCase));

        var roles = new RoleResolver(
            config,
            string.IsNullOrWhiteSpace(projectRole) ? null : projectRole,
            string.Equals(isTestProject, "true", StringComparison.OrdinalIgnoreCase),
            looksLikeTests);

#pragma warning disable RS1035 // Suppression expiry dates are compared with today's date by design.
        var today = DateTime.UtcNow.Date;
#pragma warning restore RS1035
        return new TwelveFactorContext(config, configFile, roles, today);
    }

    public FileRole GetRole(SyntaxTree tree, CancellationToken cancellationToken) =>
        _treeRoles.GetOrAdd(tree, t =>
        {
            bool topLevel = t.GetRoot(cancellationToken) is CompilationUnitSyntax unit && unit.Members.Any(m => m is GlobalStatementSyntax);
            return _roles.Resolve(t.FilePath, topLevel);
        });

    public FileRole GetRole(string path) => _roles.Resolve(path);

    /// <summary>
    /// The level for a rule whose verdict depends on knowing the file's role. Without a
    /// human-supplied role (config glob or project property) it drops to Review, unless the profile is strict.
    /// </summary>
    public RuleLevel RoleDependentLevel(RuleLevel level, FileRole role)
    {
        if (role.IsExplicit || Config?.Profile == Profile.Strict)
        {
            return level;
        }

        return RuleLevel.Review;
    }

    public bool IsSuppressed(string ruleId, FileRole role) => Config?.IsSuppressed(ruleId, role.RelativePath, Today) == true;

    public void Report(Action<Diagnostic> report, DiagnosticDescriptor descriptor, Location location, FileRole role, RuleLevel level, params object?[] messageArgs)
    {
        if (IsSuppressed(descriptor.Id, role))
        {
            return;
        }

        var properties = ImmutableDictionary<string, string?>.Empty
            .Add(Descriptors.LevelProperty, level.ToString())
            .Add(Descriptors.RoleProperty, FileRole.Describe(role.Role));
        report(Diagnostic.Create(descriptor, location, Descriptors.SeverityFor(level), additionalLocations: null, properties, messageArgs));
    }

    public static Location LocationInFile(AdditionalText file, SourceText text, int start, int length)
    {
        start = Math.Max(0, Math.Min(start, text.Length));
        int end = Math.Max(start, Math.Min(start + length, text.Length));
        var span = TextSpan.FromBounds(start, end);
        return Location.Create(file.Path, span, text.Lines.GetLinePositionSpan(span));
    }

    private static AdditionalText? FindConfigFile(ImmutableArray<AdditionalText> files, string? configuredPath)
    {
        AdditionalText? byName = null;
        foreach (var file in files)
        {
            if (!string.IsNullOrEmpty(configuredPath) && SamePath(file.Path, configuredPath!))
            {
                return file;
            }

            if (byName == null && string.Equals(Files.FileClassifier.FileName(file.Path), TwelveFactorConfig.FileName, StringComparison.OrdinalIgnoreCase))
            {
                byName = file;
            }
        }

        return byName;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Glob.NormalizePath(a), Glob.NormalizePath(b), StringComparison.OrdinalIgnoreCase);
}
