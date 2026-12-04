using Test = TwelveFactor.Analyzers.Tests.Infrastructure.AnalyzerTest<TwelveFactor.Analyzers.Analyzers.ListenAddressAnalyzer>;

namespace TwelveFactor.Analyzers.Tests;

public class ListenAddressAnalyzerTests
{
    [Fact]
    public Task Flags_hardcoded_urls_and_ports() => Test.VerifyAsync("""
        using System.Net;
        using System.Net.Sockets;
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Hosting;

        class Host
        {
            void Configure(string[] args)
            {
                var builder = WebApplication.CreateBuilder(args);
                builder.WebHost.UseUrls({|TF0701:"http://0.0.0.0:5000"|});
                builder.WebHost.UseSetting("urls", {|TF0701:"http://+:5001"|});
                builder.WebHost.ConfigureKestrel(options =>
                {
                    options.ListenAnyIP({|TF0701:8080|});
                    options.Listen(IPAddress.Loopback, {|TF0701:8081|});
                    options.Listen({|TF0701:new IPEndPoint(IPAddress.Any, 8082)|});
                });
                var app = builder.Build();
                app.Urls.Add({|TF0701:"http://*:5002"|});
                app.Run({|TF0701:"http://localhost:5003"|});
            }

            TcpListener Raw() => new TcpListener(IPAddress.Any, {|TF0701:9000|});
        }
        """);

    [Fact]
    public Task Allows_addresses_from_the_environment() => Test.VerifyAsync("""
        using System;
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Hosting;

        class Host
        {
            void Configure(string[] args)
            {
                var builder = WebApplication.CreateBuilder(args);
                var port = int.Parse(Environment.GetEnvironmentVariable("PORT") ?? "8080");
                builder.WebHost.ConfigureKestrel(options =>
                {
                    options.ListenAnyIP(port);
                    options.ListenLocalhost(0);
                });
                builder.WebHost.UseUrls(Environment.GetEnvironmentVariable("URLS")!);
                var app = builder.Build();
                app.Run();
            }
        }
        """);
}
