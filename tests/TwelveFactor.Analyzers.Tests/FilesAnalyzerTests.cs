using Microsoft.CodeAnalysis;
using Test = TwelveFactor.Analyzers.Tests.Infrastructure.AnalyzerTest<TwelveFactor.Analyzers.Analyzers.FilesAnalyzer>;

namespace TwelveFactor.Analyzers.Tests;

public class FilesAnalyzerTests
{
    private const string AnyCode = "class Placeholder { }";

    private static Test NewTest() => new Test().WithSource("/repo/src/Web/Placeholder.cs", AnyCode);

    [Fact]
    public Task Flags_secrets_in_appsettings() => NewTest()
        .WithAdditionalFile("/repo/src/Web/appsettings.Development.json", """
            {
              // Comments are allowed in .NET settings files.
              "ConnectionStrings": {
                "Primary": {|TF0302:"Server=db;Database=app;User Id=sa;Password=Sup3r!Secret"|},
                "Reporting": "Server=db;Database=reports;Trusted_Connection=True"
              },
              "Stripe": {
                "SecretKey": {|TF0302:"q8Zr2LmP0xVb7NcT4kWe1"|},
                "PublishableKey": "pk_test_abc"
              },
              "Smtp": { "Password": "", "ApiKey": "<set in environment>" },
            }
            """)
        .RunAsync();

    [Fact]
    public Task Flags_secrets_in_launch_settings_environment_variables() => NewTest()
        .WithAdditionalFile("/repo/src/Web/Properties/launchSettings.json", """
            {
              "profiles": {
                "web": {
                  "commandName": "Project",
                  "applicationUrl": "https://localhost:7001;http://localhost:5000",
                  "environmentVariables": {
                    "ASPNETCORE_ENVIRONMENT": "Development",
                    "STRIPE_API_KEY": {|TF0302:"Lk2Pq9Zx7Rv4Tb1Mn8Ws"|}
                  }
                }
              }
            }
            """)
        .RunAsync();

    [Fact]
    public Task Ignores_other_json_files() => NewTest()
        .WithAdditionalFile("/repo/src/Web/wwwroot/data.json", """{ "Password": "Hunter2!x" }""")
        .RunAsync();

    [Fact]
    public Task Flags_serilog_file_sink_in_appsettings() => NewTest()
        .WithAdditionalFile("/repo/src/Web/appsettings.json", """
            {
              "Serilog": {
                "WriteTo": [
                  { "Name": "Console" },
                  { "Name": {|TF1101:"File"|}, "Args": { "path": "logs/app.log" } }
                ]
              }
            }
            """)
        .RunAsync();

    [Fact]
    public Task Flags_nlog_file_target() => NewTest()
        .WithAdditionalFile("/repo/src/Web/nlog.config", """
            <?xml version="1.0" encoding="utf-8" ?>
            <nlog xmlns="http://www.nlog-project.org/schemas/NLog.xsd" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <targets>
                <target xsi:type="Console" name="console" />
                {|TF1101:<target|} xsi:type="File" name="file" fileName="logs/app.log" />
              </targets>
            </nlog>
            """)
        .RunAsync();

    [Fact]
    public Task Flags_log4net_appender_and_trace_listener() => NewTest()
        .WithAdditionalFile("/repo/src/Web/web.config", """
            <configuration>
              <log4net>
                {|TF1101:<appender|} name="R" type="log4net.Appender.RollingFileAppender, log4net">
                  <file value="logs/app.log" />
                </appender>
                <appender name="C" type="log4net.Appender.ConsoleAppender" />
              </log4net>
              <system.diagnostics>
                <trace>
                  <listeners>
                    {|TF1101:<add|} name="file" type="System.Diagnostics.TextWriterTraceListener" initializeData="trace.log" />
                    <add name="console" type="System.Diagnostics.ConsoleTraceListener" />
                  </listeners>
                </trace>
              </system.diagnostics>
            </configuration>
            """)
        .RunAsync();

    [Fact]
    public Task Log_files_in_tests_are_not_reported() => NewTest()
        .WithConfig("{}")
        .WithAdditionalFile("/repo/tests/Web.Tests/nlog.config", """
            <nlog><targets><target type="File" name="file" fileName="test.log" /></targets></nlog>
            """)
        .RunAsync();

    [Fact]
    public Task Reports_invalid_config() => NewTest()
        .WithConfig("""
            {
              "profile": {|#0:"relaxed"|},
              {|#1:"rules"|}: {},
              "roles": { {|#2:"domain"|}: ["src/Domain/**"] }
            }
            """)
        .Expect(
            Test.Diagnostic("TF0001").WithLocation(0).WithArguments("Unknown profile 'relaxed'; use \"pragmatic\" or \"strict\""),
            Test.Diagnostic("TF0001").WithLocation(1).WithArguments("Unknown property 'rules'"),
            Test.Diagnostic("TF0001").WithLocation(2).WithArguments("Unknown role 'domain'; use core, adapter, host, admin, test or ignore"))
        .RunAsync();

    [Fact]
    public Task Reports_expired_suppression() => NewTest()
        .WithConfig("""
            {
              "suppressions": [
                {|#0:{ "rule": "TF0603", "path": "src/Api/Exports/**", "reason": "Temp files", "expires": "2020-03-31" }|},
                { "rule": "TF0304", "path": "src/Api/**", "reason": "Still valid", "expires": "2999-03-31" }
              ]
            }
            """)
        .Expect(Test.Diagnostic("TF0002").WithLocation(0).WithSeverity(DiagnosticSeverity.Info).WithArguments("TF0603", "src/Api/Exports/**", "2020-03-31"))
        .RunAsync();

    [Fact]
    public Task Suppression_applies_to_file_findings() => NewTest()
        .WithConfig("""
            {
              "suppressions": [
                { "rule": "TF0302", "path": "src/Web/appsettings.Development.json", "reason": "Local container password, rotated", "expires": "2999-01-01" }
              ]
            }
            """)
        .WithAdditionalFile("/repo/src/Web/appsettings.Development.json", """
            { "ConnectionStrings": { "Primary": "Server=localhost;User Id=sa;Password=LocalOnly1!" } }
            """)
        .RunAsync();
}
