using System.Reflection;
using System.Text.Json;
using TwelveFactor.Analyzers.Configuration;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Analyzers.Tests.Core;

/// <summary>Keeps schema/twelvefactor.schema.json, the config loader and the rule docs in step.</summary>
public class SchemaTests
{
    private static readonly string Root = FindRoot();

    private static readonly JsonElement Schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "schema", "twelvefactor.schema.json"))).RootElement;

    [Theory]
    [InlineData("TopLevelKeys", "")]
    [InlineData("AppKeys", "definitions/app")]
    [InlineData("BackingServiceKeys", "definitions/backingService")]
    [InlineData("SuppressionKeys", "definitions/suppression")]
    [InlineData("EnvironmentCheckKeys", "properties/environmentChecks")]
    [InlineData("LoggingKeys", "properties/logging")]
    [InlineData("IpcKeys", "properties/ipc")]
    public void Schema_and_loader_accept_the_same_properties(string loaderField, string schemaPath)
    {
        var field = typeof(ConfigLoader).GetField(loaderField, BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException($"ConfigLoader has no field {loaderField}");
        var loaderKeys = ((string[])field.GetValue(null)!).OrderBy(k => k, StringComparer.Ordinal);

        Assert.Equal(loaderKeys, PropertyNames(schemaPath));
    }

    [Fact]
    public void Schema_lists_every_role()
    {
        var roles = Enum.GetValues<Role>().Where(r => r != Role.Unknown).Select(r => r.ToString().ToLowerInvariant()).OrderBy(r => r, StringComparer.Ordinal);

        Assert.Equal(roles, PropertyNames("properties/roles"));
        Assert.Equal(roles, Navigate("definitions/roleName").GetProperty("enum").EnumerateArray().Select(e => e.GetString()!).OrderBy(r => r, StringComparer.Ordinal));
    }

    [Fact]
    public void Every_implemented_rule_has_a_doc_page()
    {
        var missing = RuleCatalog.All
            .Where(r => r.Implemented)
            .Where(r => !File.Exists(Path.Combine(Root, "docs", "rules", r.Id + ".md")))
            .Select(r => r.Id);

        Assert.Empty(missing);
    }

    private static IEnumerable<string> PropertyNames(string path) =>
        Navigate(path).GetProperty("properties").EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal);

    private static JsonElement Navigate(string path)
    {
        var element = Schema;
        foreach (string segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            element = element.GetProperty(segment);
        }

        return element;
    }

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "TwelveFactor.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root above " + AppContext.BaseDirectory);
    }
}
