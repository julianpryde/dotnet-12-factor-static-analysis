using TwelveFactor.Analyzers.Tests.Infrastructure;
using Test = TwelveFactor.Analyzers.Tests.Infrastructure.AnalyzerTest<TwelveFactor.Analyzers.Analyzers.EnvironmentBranchingAnalyzer>;

namespace TwelveFactor.Analyzers.Tests;

public class EnvironmentBranchingAnalyzerTests
{
    private const string Config = """
        {
          "roles": {
            "core": ["src/Core/**"],
            "adapter": ["src/Infrastructure/**"],
            "host": ["src/Web/Program.cs"]
          }
        }
        """;

    private const string PricingService = """
        using Microsoft.Extensions.Hosting;

        public class PricingService
        {
            private readonly IHostEnvironment _env;
            public PricingService(IHostEnvironment env) => _env = env;
            public decimal Discount() => _env.{|#0:IsProduction()|} ? 0m : 0.5m;
        }
        """;

    [Fact]
    public Task Core_code_branching_is_a_violation() => new Test()
        .WithConfig(Config)
        .WithSource("/repo/src/Core/PricingService.cs", PricingService)
        .Expect(Test.Diagnostic("TF0304").WithLocation(0).WithArguments("IsProduction()", "core"))
        .RunAsync();

    [Fact]
    public Task Without_config_it_is_only_review() => new Test()
        .WithSource("/repo/src/Core/PricingService.cs", PricingService)
        .Expect(Test.Review("TF0304").WithLocation(0).WithArguments("IsProduction()", "unclassified"))
        .RunAsync();

    [Fact]
    public Task Unmapped_file_is_review_in_pragmatic_profile() => new Test()
        .WithConfig(Config)
        .WithSource("/repo/src/Other/PricingService.cs", PricingService)
        .Expect(Test.Review("TF0304").WithLocation(0).WithArguments("IsProduction()", "unclassified"))
        .RunAsync();

    [Fact]
    public Task Unmapped_file_is_violation_in_strict_profile() => new Test()
        .WithConfig("""{ "profile": "strict", "roles": { "core": ["src/Core/**"] } }""")
        .WithSource("/repo/src/Other/PricingService.cs", PricingService)
        .Expect(Test.Diagnostic("TF0304").WithLocation(0).WithArguments("IsProduction()", "unclassified"))
        .RunAsync();

    [Fact]
    public Task Project_property_role_counts_as_human_supplied() => new Test()
        .WithProjectProperty("TwelveFactorRole", "core")
        .WithSource("/repo/src/Core/PricingService.cs", PricingService)
        .Expect(Test.Diagnostic("TF0304").WithLocation(0).WithArguments("IsProduction()", "core"))
        .RunAsync();

    [Fact]
    public Task Allowed_in_host() => new Test()
        .WithConfig(Config)
        .WithSource("/repo/src/Web/Program.cs", """
            using Microsoft.AspNetCore.Builder;
            using Microsoft.Extensions.Hosting;

            public static class Program
            {
                public static void Main(string[] args)
                {
                    var app = WebApplication.CreateBuilder(args).Build();
                    if (app.Environment.IsDevelopment())
                    {
                        app.UseDeveloperExceptionPage();
                    }
                    app.Run();
                }
            }
            """)
        .RunAsync();

    [Fact]
    public Task Top_level_program_is_treated_as_host_without_config() => new Test()
        .AsConsoleApp()
        .WithSource("/repo/src/Web/Startup.Main.cs", """
            using Microsoft.AspNetCore.Builder;
            using Microsoft.Extensions.Hosting;

            var app = WebApplication.CreateBuilder(args).Build();
            if (app.Environment.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
            }
            app.Run();
            """)
        .RunAsync();

    [Fact]
    public Task Allowed_roles_come_from_config() => new Test()
        .WithConfig("""
            {
              "roles": { "adapter": ["src/Infrastructure/**"] },
              "environmentChecks": { "allowedIn": ["host", "adapter"], "reason": "Local emulators" }
            }
            """)
        .WithSource("/repo/src/Infrastructure/PricingService.cs", PricingService.Replace("{|#0:", "").Replace("|}", ""))
        .RunAsync();

    [Fact]
    public Task Flags_environment_name_comparisons_but_not_other_uses() => new Test()
        .WithConfig(Config)
        .WithSource("/repo/src/Core/Feature.cs", """
            using Microsoft.Extensions.Hosting;

            public class Feature
            {
                private readonly IHostEnvironment _env;
                public Feature(IHostEnvironment env) => _env = env;

                public bool A() => {|#0:_env.EnvironmentName|} == "Staging";
                public bool B() => {|#1:_env.EnvironmentName|}.Equals("QA");
                public int C() => {|#2:_env.EnvironmentName|} switch { "Production" => 1, _ => 0 };
                public string D() => $"appsettings.{_env.EnvironmentName}.json";
            }
            """)
        .Expect(
            Test.Diagnostic("TF0304").WithLocation(0).WithArguments("EnvironmentName", "core"),
            Test.Diagnostic("TF0304").WithLocation(1).WithArguments("EnvironmentName", "core"),
            Test.Diagnostic("TF0304").WithLocation(2).WithArguments("EnvironmentName", "core"))
        .RunAsync();

    [Fact]
    public Task Flags_reading_the_environment_name_variable_and_config_key() => new Test()
        .WithConfig(Config)
        .WithSource("/repo/src/Core/Flags.cs", """
            using System;
            using Microsoft.Extensions.Configuration;

            public class Flags
            {
                public bool Verbose() => Environment.{|TF0304:GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")|} == "Development";
                public string Env(IConfiguration config) => {|TF0304:config["DOTNET_ENVIRONMENT"]|};
                public string Other() => Environment.GetEnvironmentVariable("PAYMENTS_URL");
            }
            """)
        .RunAsync();

    [Fact]
    public Task Skips_tests() => new Test()
        .WithProjectProperty("IsTestProject", "true")
        .WithSource("/repo/tests/PricingTests.cs", PricingService.Replace("{|#0:", "").Replace("|}", ""))
        .RunAsync();

    [Fact]
    public Task Honours_suppression() => new Test()
        .WithConfig("""
            {
              "roles": { "core": ["src/Core/**"] },
              "suppressions": [
                { "rule": "TF0304", "path": "src/Core/PricingService.cs", "reason": "Migrating to a feature flag", "expires": "2999-12-31" }
              ]
            }
            """)
        .WithSource("/repo/src/Core/PricingService.cs", PricingService.Replace("{|#0:", "").Replace("|}", ""))
        .RunAsync();
}
