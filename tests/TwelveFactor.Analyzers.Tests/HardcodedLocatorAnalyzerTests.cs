using TwelveFactor.Analyzers.Tests.Infrastructure;
using Test = TwelveFactor.Analyzers.Tests.Infrastructure.AnalyzerTest<TwelveFactor.Analyzers.Analyzers.HardcodedLocatorAnalyzer>;

namespace TwelveFactor.Analyzers.Tests;

public class HardcodedLocatorAnalyzerTests
{
    [Fact]
    public Task Flags_literal_smtp_host_and_http_base_address() => Test.VerifyAsync("""
        using System;
        using System.Net.Http;
        using System.Net.Mail;

        class Clients
        {
            SmtpClient Mail() => new SmtpClient({|TF0401:"smtp.example.com"|}, 25);
            HttpClient Payments() => new HttpClient { BaseAddress = {|TF0401:new Uri("https://payments.example.com/")|} };
            void Reconfigure(SmtpClient client) => client.Host = {|TF0401:"smtp2.example.com"|};
        }
        """);

    [Fact]
    public Task Flags_vendor_clients_including_constants() => new Test()
        .WithStubs(Stubs.StackExchangeRedis, Stubs.SqlClient, Stubs.EntityFrameworkSqlServer)
        .WithSource("/repo/src/Infrastructure/Data.cs", """
            using Microsoft.Data.SqlClient;
            using Microsoft.EntityFrameworkCore;
            using StackExchange.Redis;

            class Data
            {
                const string Primary = "Server=db.internal;Database=app;Trusted_Connection=True";

                void Wire(DbContextOptionsBuilder options)
                {
                    var redis = ConnectionMultiplexer.Connect({|TF0401:"localhost:6379"|});
                    var sql = new SqlConnection({|TF0401:Primary|});
                    sql.ConnectionString = {|TF0401:"Server=" + "db2;Database=app"|};
                    options.UseSqlServer({|TF0401:"Server=db;Database=app;Trusted_Connection=True"|});
                }
            }
            """)
        .RunAsync();

    [Fact]
    public Task Allows_configuration_and_named_connection_strings() => new Test()
        .WithStubs(Stubs.SqlClient, Stubs.EntityFrameworkSqlServer)
        .WithSource("/repo/src/Infrastructure/Data.cs", """
            using System;
            using Microsoft.Data.SqlClient;
            using Microsoft.EntityFrameworkCore;
            using Microsoft.Extensions.Configuration;

            class Data
            {
                void Wire(DbContextOptionsBuilder options, IConfiguration config)
                {
                    var sql = new SqlConnection(config.GetConnectionString("Primary"));
                    var fromEnv = new SqlConnection(Environment.GetEnvironmentVariable("DATABASE_URL"));
                    options.UseSqlServer("Name=ConnectionStrings:Primary");
                }
            }
            """)
        .RunAsync();

    [Fact]
    public Task Skips_tests() => new Test()
        .WithProjectProperty("IsTestProject", "true")
        .WithSource("/repo/tests/MailTests.cs", """
            using System.Net.Mail;
            class MailTests { SmtpClient Mail() => new SmtpClient("localhost", 2525); }
            """)
        .RunAsync();
}
