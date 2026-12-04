using TwelveFactor.Analyzers.Analyzers;
using TwelveFactor.Analyzers.Tests.Infrastructure;
using Test = TwelveFactor.Analyzers.Tests.Infrastructure.AnalyzerTest<TwelveFactor.Analyzers.Analyzers.SecretsInCodeAnalyzer>;

namespace TwelveFactor.Analyzers.Tests;

public class SecretsInCodeAnalyzerTests
{
    [Fact]
    public Task Flags_connection_string_with_password() => Test.VerifyAsync("""
        class Db
        {
            string cs = {|TF0301:"Server=db;Database=app;User Id=sa;Password=Hunter2!x"|};
        }
        """);

    [Fact]
    public Task Flags_redis_style_password() => Test.VerifyAsync("""
        class Cache
        {
            string cs = {|TF0301:"cache.internal:6379,password=Zq81mXvT,ssl=True"|};
        }
        """);

    [Fact]
    public Task Flags_high_entropy_value_in_credential_named_const() => Test.VerifyAsync("""
        class Payments
        {
            private const string ApiKey = {|TF0301:"q8Zr2LmP0xVb7NcT4kWe"|};
        }
        """);

    [Fact]
    public Task Flags_literal_passed_to_password_parameter() => Test.VerifyAsync("""
        class Ftp
        {
            void Connect(string user, string password) { }
            void Run() => Connect("deploy", {|TF0301:"S3cure!pw"|});
        }
        """);

    [Fact]
    public Task Flags_password_in_url() => Test.VerifyAsync("""
        class Bus
        {
            string url = {|TF0301:"amqp://app:Xk9mQ2vR@rabbit.internal:5672"|};
        }
        """);

    [Fact]
    public Task Flags_settings_indexer_and_dictionary_keys() => Test.VerifyAsync("""
        using System.Collections.Generic;
        class Settings
        {
            void Configure()
            {
                var settings = new Dictionary<string, string>
                {
                    ["Stripe:SecretKey"] = {|TF0301:"Tq3vXe9LmZ27bWc0Kd5R"|},
                    ["Stripe:PublishableKey"] = "pk_test_short",
                };
                settings.Add("Mail:Password", {|TF0301:"mailpass99"|});
            }
        }
        """);

    [Fact]
    public Task Flags_known_token_format()
    {
        // Built at runtime so this test file does not itself contain a token-shaped string.
        string token = "AK" + "IA" + "QWERTYUIOPASDFGH";
        return Test.VerifyAsync($$"""
            class Aws
            {
                string id = {|TF0301:"{{token}}"|};
            }
            """);
    }

    [Fact]
    public Task Ignores_placeholders_config_keys_and_labels() => Test.VerifyAsync("""
        class Fine
        {
            string format = "Server={0};Database=app;User Id=sa;Password={1}";
            string empty = "Server=db;Password=;";
            string env = "Server=db;Password=${DB_PASSWORD}";
            string integrated = "Server=db;Database=app;Trusted_Connection=True";
            const string ApiKey = "Stripe:ApiKey";
            const string Token = "GITHUB_TOKEN";
            const string PasswordLabel = "Enter your password";
            const string ApiKeyHeaderName = "X-Api-Key";
            const string ClientSecret = "<set-in-environment>";
            string localUrl = "http://localhost:5000/api";
        }
        """);

    [Fact]
    public Task Skips_ignored_paths() => new Test()
        .WithConfig("""{ "roles": { "ignore": ["src/Fixtures/**"] } }""")
        .WithSource("/repo/src/Fixtures/Data.cs", """
            class Fixture { string cs = "Server=db;Password=Hunter2!x"; }
            """)
        .RunAsync();

    [Fact]
    public Task Still_flags_test_code() => new Test()
        .WithProjectProperty("IsTestProject", "true")
        .WithSource("/repo/tests/DbTests.cs", """
            class DbTests { string cs = {|TF0301:"Server=db;Password=Hunter2!x"|}; }
            """)
        .RunAsync();

    [Fact]
    public Task Honours_unexpired_suppression() => new Test()
        .WithConfig("""
            {
              "suppressions": [
                { "rule": "TF0301", "path": "src/Legacy/**", "reason": "Rotating this week", "expires": "2999-01-01" }
              ]
            }
            """)
        .WithSource("/repo/src/Legacy/Old.cs", """
            class Old { string cs = "Server=db;Password=Hunter2!x"; }
            """)
        .RunAsync();

    [Fact]
    public Task Reports_again_once_suppression_expires() => new Test()
        .WithConfig("""
            {
              "suppressions": [
                { "rule": "TF0301", "path": "src/Legacy/**", "reason": "Was rotating", "expires": "2020-01-01" }
              ]
            }
            """)
        .WithSource("/repo/src/Legacy/Old.cs", """
            class Old { string cs = {|TF0301:"Server=db;Password=Hunter2!x"|}; }
            """)
        .RunAsync();
}
