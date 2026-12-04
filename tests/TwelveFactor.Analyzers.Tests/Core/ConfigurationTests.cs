using TwelveFactor.Analyzers.Configuration;

namespace TwelveFactor.Analyzers.Tests.Core;

public class GlobTests
{
    [Theory]
    [InlineData("src/Grc.Domain/**", "src/Grc.Domain/Orders/Order.cs", true)]
    [InlineData("src/Grc.Domain/**", "src/Grc.DomainX/Order.cs", false)]
    [InlineData("src/Grc.Infrastructure.*/**", "src/Grc.Infrastructure.Redis/Cache.cs", true)]
    [InlineData("src/Grc.Infrastructure.*/**", "src/Grc.Infrastructure/Cache.cs", false)]
    [InlineData("**/obj/**", "src/App/obj/Debug/x.cs", true)]
    [InlineData("**/obj/**", "obj/x.cs", true)]
    [InlineData("**/Migrations/*.Designer.cs", "src/Data/Migrations/2026_Init.Designer.cs", true)]
    [InlineData("**/Migrations/*.Designer.cs", "src/Data/Migrations/Sub/2026_Init.Designer.cs", false)]
    [InlineData("src/Grc.Api/Program.cs", "src/grc.api/program.cs", true)]
    [InlineData("./scripts/**", "scripts/seed.sql", true)]
    [InlineData("src/{Api,Worker}/Program.cs", "src/Worker/Program.cs", true)]
    [InlineData("src/?pi/*.cs", "src/Api/A.cs", true)]
    [InlineData("tests/**", "src\\tests\\A.cs", false)]
    public void Matches(string pattern, string path, bool expected) =>
        Assert.Equal(expected, Glob.Create(pattern).IsMatch(path));

    [Theory]
    [InlineData("/repo/", "/repo/src/A.cs", "src/A.cs")]
    [InlineData("C:\\repo", "C:\\repo\\src\\A.cs", "src/A.cs")]
    [InlineData("/repo/", "/other/A.cs", null)]
    public void Relative_paths(string root, string path, string? expected) =>
        Assert.Equal(expected, Glob.GetRelativePath(root, path));
}

public class ConfigLoaderTests
{
    // The example from the plan, as JSONC.
    private const string PlanExample = """
        {
          "$schema": "https://example.invalid/twelvefactor.schema.json",
          "profile": "pragmatic",            // or "strict"
          "apps": [
            { "name": "grc-api",
              "project": "src/Grc.Api/Grc.Api.csproj",
              "processTypes": {
                "web":    "Grc.Api",
                "worker": "src/Grc.Worker/Grc.Worker.csproj",
                "admin":  "src/Grc.Migrations/Grc.Migrations.csproj" } }
          ],
          "roles": {
            "core":    ["src/Grc.Domain/**", "src/Grc.Application/**"],
            "adapter": ["src/Grc.Infrastructure.*/**"],
            "host":    ["src/Grc.Api/Program.cs", "src/Grc.Worker/Program.cs"],
            "admin":   ["src/Grc.Migrations/**", "scripts/**"],
            "test":    ["tests/**"],
            "ignore":  ["**/obj/**", "**/Migrations/*.Designer.cs"]
          },
          "backingServices": [
            { "name": "primary-db", "kind": "sqlserver", "version": "2022",
              "configKey": "ConnectionStrings:Primary",
              "coreMayUse": ["Grc.Application.IGrcDbContext"],
              "adapters": ["src/Grc.Infrastructure.SqlServer/**"] },
            { "name": "cache", "kind": "redis", "version": "7.4",
              "configKey": "Redis:Url",
              "coreMayUse": ["Microsoft.Extensions.Caching.Distributed.IDistributedCache"],
              "adapters": ["src/Grc.Infrastructure.Redis/**"] }
          ],
          "environmentChecks": {
            "allowedIn": ["host"],
            "reason": "Developer exception page and Swagger only"
          },
          "logging": { "allowStderr": true, "allowedExporters": ["otlp"] },
          "ipc": { "allowed": [] },
          "suppressions": [
            { "rule": "TF0603", "path": "src/Grc.Api/Exports/**",
              "reason": "Temp files deleted within the request",
              "expires": "2027-03-31" }
          ]
        }
        """;

    [Fact]
    public void Loads_the_plan_example_without_errors()
    {
        var config = ConfigLoader.Load(PlanExample, "/repo/twelvefactor.json");

        Assert.Empty(config.Diagnostics);
        Assert.Equal("/repo/", config.RootDirectory);
        Assert.Equal(Profile.Pragmatic, config.Profile);
        var app = Assert.Single(config.Apps);
        Assert.Equal("src/Grc.Worker/Grc.Worker.csproj", app.ProcessTypes["worker"]);
        Assert.Equal(2, config.BackingServices.Count);
        Assert.Equal("7.4", config.BackingServices[1].Version);
        Assert.Equal(new[] { Role.Host }, config.EnvironmentChecksAllowedIn);
        Assert.Equal(new[] { "otlp" }, config.AllowedExporters);
        var suppression = Assert.Single(config.Suppressions);
        Assert.Equal(new DateTime(2027, 3, 31), suppression.Expires);

        // Precedence: ignore, test, host, admin, adapter, core.
        Assert.Equal(Role.Ignore, config.Roles[0].Role);
        Assert.Equal(Role.Core, config.Roles[^1].Role);
    }

    [Fact]
    public void Suppressions_expire_after_their_date()
    {
        var config = ConfigLoader.Load(PlanExample, "/repo/twelvefactor.json");
        Assert.True(config.IsSuppressed("TF0603", "src/Grc.Api/Exports/Report.cs", new DateTime(2027, 3, 31)));
        Assert.False(config.IsSuppressed("TF0603", "src/Grc.Api/Exports/Report.cs", new DateTime(2027, 4, 1)));
        Assert.False(config.IsSuppressed("TF0604", "src/Grc.Api/Exports/Report.cs", new DateTime(2027, 1, 1)));
        Assert.False(config.IsSuppressed("TF0603", "src/Grc.Api/Other.cs", new DateTime(2027, 1, 1)));
    }

    [Fact]
    public void Flags_unknown_nested_properties_with_a_hint_for_case_typos()
    {
        var config = ConfigLoader.Load("""
            {
              "Profile": "strict",
              "environmentChecks": { "allowedin": ["core"], "// note": "comments are fine" },
              "suppressions": [ { "rule": "TF0304", "path": "src/**", "reason": "r", "expires": "2027-01-01", "owner": "me" } ]
            }
            """, "/repo/twelvefactor.json");

        Assert.Equal(
            new[]
            {
                "Unknown property 'Profile'; did you mean 'profile'?",
                "Unknown property 'allowedin' in 'environmentChecks'; did you mean 'allowedIn'?",
                "Unknown property 'owner' in a suppression",
            },
            config.Diagnostics.Select(d => d.Message));

        // The misspelled key is not read, so the default still applies; the valid suppression is kept.
        Assert.Equal(new[] { Role.Host }, config.EnvironmentChecksAllowedIn);
        Assert.Single(config.Suppressions);
    }

    [Fact]
    public void Collects_errors_and_keeps_what_it_can()
    {
        var config = ConfigLoader.Load("""
            {
              "roles": { "core": "src/Core/**", "adapter": [42] },
              "suppressions": [
                { "rule": "TF0304", "path": "src/**", "expires": "2027-01-01" },
                { "rule": "X1", "path": "src/**", "reason": "r", "expires": "soon" }
              ],
              "logging": { "allowStderr": "yes" }
            }
            """, "/repo/twelvefactor.json");

        Assert.Single(config.Roles);
        Assert.Empty(config.Suppressions);
        Assert.Contains(config.Diagnostics, d => d.Message.Contains("'adapters'") || d.Message.Contains("must contain only strings"));
        Assert.Contains(config.Diagnostics, d => d.Message == "Missing required property 'reason'");
        Assert.Contains(config.Diagnostics, d => d.Message.Contains("'X1' is not a rule ID"));
        Assert.Contains(config.Diagnostics, d => d.Message.Contains("yyyy-MM-dd"));
        Assert.Contains(config.Diagnostics, d => d.Message.Contains("'allowStderr' must be true or false"));
    }

    [Fact]
    public void Invalid_json_is_one_error()
    {
        var config = ConfigLoader.Load("{ \"roles\": ", "/repo/twelvefactor.json");
        var error = Assert.Single(config.Diagnostics);
        Assert.StartsWith("twelvefactor.json is not valid JSON", error.Message);
    }

    [Fact]
    public void Comment_keys_are_allowed()
    {
        var config = ConfigLoader.Load("""{ "//": "notes", "roles": { "//": "more notes" } }""", "/repo/twelvefactor.json");
        Assert.Empty(config.Diagnostics);
    }
}

public class RoleResolverTests
{
    private static readonly TwelveFactorConfig Config = ConfigLoader.Load("""
        {
          "roles": {
            "core": ["src/**"],
            "host": ["src/Api/Program.cs"],
            "ignore": ["src/Generated/**"]
          }
        }
        """, "/repo/twelvefactor.json");

    [Theory]
    [InlineData("/repo/src/Domain/Order.cs", Role.Core, RoleSource.Config)]
    [InlineData("/repo/src/Api/Program.cs", Role.Host, RoleSource.Config)]
    [InlineData("/repo/src/Generated/X.cs", Role.Ignore, RoleSource.Config)]
    [InlineData("/repo/tests/Api.Tests/OrderTests.cs", Role.Test, RoleSource.Heuristic)]
    [InlineData("/repo/tools/Program.cs", Role.Host, RoleSource.Heuristic)]
    [InlineData("/repo/tools/Thing.cs", Role.Unknown, RoleSource.None)]
    public void Resolves_with_config(string path, Role role, RoleSource source)
    {
        var resolved = new RoleResolver(Config, projectRole: null, isTestProject: false, looksLikeTestProject: false).Resolve(path);
        Assert.Equal(role, resolved.Role);
        Assert.Equal(source, resolved.Source);
    }

    [Fact]
    public void Project_property_beats_heuristics()
    {
        var resolver = new RoleResolver(null, projectRole: "adapter", isTestProject: false, looksLikeTestProject: false);
        var role = resolver.Resolve("/repo/src/Redis/Program.cs");
        Assert.Equal(Role.Adapter, role.Role);
        Assert.True(role.IsExplicit);
    }

    [Fact]
    public void Test_projects_are_tests()
    {
        Assert.Equal(Role.Test, new RoleResolver(null, null, isTestProject: true, looksLikeTestProject: false).Resolve("/x/A.cs").Role);
        Assert.Equal(Role.Test, new RoleResolver(null, null, isTestProject: false, looksLikeTestProject: true).Resolve("/x/A.cs").Role);
        Assert.True(RoleResolver.HasTestProjectName("Shop.Api.IntegrationTests"));
        Assert.False(RoleResolver.HasTestProjectName("Shop.Testing"));
    }
}
