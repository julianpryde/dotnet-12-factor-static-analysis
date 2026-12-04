using Microsoft.CodeAnalysis;
using Test = TwelveFactor.Analyzers.Tests.Infrastructure.AnalyzerTest<TwelveFactor.Analyzers.Analyzers.DataProtectionKeysAnalyzer>;

namespace TwelveFactor.Analyzers.Tests;

public class DataProtectionKeysAnalyzerTests
{
    [Fact]
    public Task Flags_AddDataProtection_without_persistence() => Test.VerifyAsync("""
        using Microsoft.AspNetCore.DataProtection;
        using Microsoft.Extensions.DependencyInjection;

        class Services
        {
            void Configure(IServiceCollection services)
            {
                {|TF0605:services.AddDataProtection()|}.SetApplicationName("shop");
            }
        }
        """);

    [Fact]
    public Task Allows_persisted_keys() => Test.VerifyAsync("""
        using System.IO;
        using Microsoft.AspNetCore.DataProtection;
        using Microsoft.Extensions.DependencyInjection;

        class Services
        {
            void Configure(IServiceCollection services)
            {
                services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo("/mnt/shared/keys"));
                services.AddAntiforgery();
            }
        }
        """);

    [Fact]
    public Task Allows_custom_xml_repository() => Test.VerifyAsync("""
        using Microsoft.AspNetCore.DataProtection.KeyManagement;
        using Microsoft.AspNetCore.DataProtection.Repositories;
        using Microsoft.Extensions.DependencyInjection;

        class Services
        {
            void Configure(IServiceCollection services, IXmlRepository repository)
            {
                services.AddDataProtection();
                services.Configure<KeyManagementOptions>(o => o.XmlRepository = repository);
            }
        }
        """);

    [Fact]
    public Task Registry_is_machine_local_so_still_flagged() => Test.VerifyAsync("""
        using Microsoft.AspNetCore.DataProtection;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Win32;

        class Services
        {
            void Configure(IServiceCollection services, RegistryKey key)
            {
                {|TF0605:services.AddDataProtection()|}.PersistKeysToRegistry(key);
            }
        }
        """);

    [Fact]
    public Task Implicit_use_is_advisory_and_reported_once() => Test.VerifyAsync(
        """
        using Microsoft.Extensions.DependencyInjection;

        class Services
        {
            void Configure(IServiceCollection services)
            {
                {|#0:services.AddAntiforgery()|};
                services.AddSession();
            }
        }
        """,
        Test.Diagnostic("TF0605").WithLocation(0).WithSeverity(DiagnosticSeverity.Info).WithArguments("AddAntiforgery() relies on ASP.NET Core Data Protection"));
}
