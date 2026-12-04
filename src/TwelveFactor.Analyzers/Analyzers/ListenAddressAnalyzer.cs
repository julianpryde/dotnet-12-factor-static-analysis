using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using TwelveFactor.Analyzers.Configuration;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Analyzers.Analyzers;

/// <summary>
/// TF0701 Hardcoded listen address. The app should bind whatever port the environment hands it.
/// Flags constant URLs, hosts and ports given to UseUrls, UseSetting("urls"), Kestrel's
/// Listen/ListenLocalhost/ListenAnyIP, WebApplication.Run/RunAsync and Urls.Add,
/// HttpListener prefixes and TcpListener. Port 0 (let the OS choose) is fine.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ListenAddressAnalyzer : DiagnosticAnalyzer
{
    private static readonly HashSet<string> UrlSettingKeys = new(StringComparer.OrdinalIgnoreCase) { "urls", "http_ports", "https_ports" };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Descriptors.HardcodedListenAddress);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var tf = TwelveFactorContext.Create(start.Options, start.Compilation, start.CancellationToken);
            start.RegisterOperationAction(ctx => AnalyzeInvocation(ctx, tf), OperationKind.Invocation);
            start.RegisterOperationAction(ctx => AnalyzeCreation(ctx, tf), OperationKind.ObjectCreation);
        });
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context, TwelveFactorContext tf)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;
        var type = method.ContainingType;

        switch (method.Name)
        {
            case "UseUrls" when type.IsInNamespace("Microsoft.AspNetCore.Hosting"):
                foreach (var argument in invocation.Arguments.Where(a => a.Parameter?.Name == "urls"))
                {
                    foreach (var value in argument.ArgumentValues())
                    {
                        if (value.TryGetConstantString(out string url))
                        {
                            Report(context, tf, value.Syntax, $"UseUrls(\"{url}\")");
                            return;
                        }
                    }
                }

                break;

            case "UseSetting" when IsWebHostBuilder(type):
                if (invocation.GetArgument("key")?.Value.TryGetConstantString(out string key) == true
                    && UrlSettingKeys.Contains(key)
                    && invocation.GetArgument("value") is { } setting
                    && setting.Value.TryGetConstantString(out string settingValue))
                {
                    Report(context, tf, setting.Value.Syntax, $"UseSetting(\"{key}\", \"{settingValue}\")");
                }

                break;

            case "Listen" or "ListenLocalhost" or "ListenAnyIP" when type.IsType("Microsoft.AspNetCore.Server.Kestrel.Core", "KestrelServerOptions"):
                CheckEndpointArguments(context, tf, invocation.Arguments, method.Name);
                break;

            case "Run" or "RunAsync" when type.IsType("Microsoft.AspNetCore.Builder", "WebApplication"):
                if (invocation.GetArgument("url") is { } runUrl && runUrl.Value.TryGetConstantString(out string url2))
                {
                    Report(context, tf, runUrl.Value.Syntax, $"{method.Name}(\"{url2}\")");
                }

                break;

            case "Add" when invocation.Arguments.Length == 1:
                bool isUrlsCollection = invocation.Instance?.WalkDownConversions() is IPropertyReferenceOperation { Property.Name: "Urls" } urls
                    && urls.Property.ContainingType.IsType("Microsoft.AspNetCore.Builder", "WebApplication");
                bool isHttpListenerPrefix = type.IsType("System.Net", "HttpListenerPrefixCollection");
                if ((isUrlsCollection || isHttpListenerPrefix) && invocation.Arguments[0].Value.TryGetConstantString(out string prefix))
                {
                    Report(context, tf, invocation.Arguments[0].Value.Syntax, isUrlsCollection ? $"Urls.Add(\"{prefix}\")" : $"Prefixes.Add(\"{prefix}\")");
                }

                break;
        }
    }

    private static void AnalyzeCreation(OperationAnalysisContext context, TwelveFactorContext tf)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        if (creation.Type.IsType("System.Net.Sockets", "TcpListener"))
        {
            CheckEndpointArguments(context, tf, creation.Arguments, "TcpListener");
        }
    }

    /// <summary>Checks port, address and endpoint arguments for constants.</summary>
    private static void CheckEndpointArguments(OperationAnalysisContext context, TwelveFactorContext tf, ImmutableArray<IArgumentOperation> arguments, string api)
    {
        foreach (var argument in arguments)
        {
            switch (argument.Parameter?.Name)
            {
                case "port":
                    if (argument.Value.TryGetConstantInt(out int port) && port != 0)
                    {
                        Report(context, tf, argument.Value.Syntax, $"{api}(port {port})");
                        return;
                    }

                    break;
                case "address" or "localaddr":
                    if (IsParsedConstantAddress(argument.Value, out string address))
                    {
                        Report(context, tf, argument.Value.Syntax, $"{api}(address {address})");
                        return;
                    }

                    break;
                case "endPoint" or "localEP":
                    if (argument.Value.WalkDownConversions() is IObjectCreationOperation endpoint
                        && endpoint.Type.IsType("System.Net", "IPEndPoint")
                        && endpoint.GetArgument("port")?.Value.TryGetConstantInt(out int endpointPort) == true
                        && endpointPort != 0)
                    {
                        Report(context, tf, argument.Value.Syntax, $"{api}(endpoint port {endpointPort})");
                        return;
                    }

                    break;
            }
        }
    }

    /// <summary>IWebHostBuilder or a type implementing it, such as WebApplicationBuilder.WebHost.</summary>
    private static bool IsWebHostBuilder(INamedTypeSymbol type) =>
        type.IsType("Microsoft.AspNetCore.Hosting", "IWebHostBuilder")
        || type.AllInterfaces.Any(i => i.IsType("Microsoft.AspNetCore.Hosting", "IWebHostBuilder"));

    private static bool IsParsedConstantAddress(IOperation value, out string address)
    {
        if (value.WalkDownConversions() is IInvocationOperation { TargetMethod.Name: "Parse" } parse
            && parse.TargetMethod.ContainingType.IsType("System.Net", "IPAddress")
            && parse.Arguments.Length > 0
            && parse.Arguments[0].Value.TryGetConstantString(out address))
        {
            return true;
        }

        address = string.Empty;
        return false;
    }

    private static void Report(OperationAnalysisContext context, TwelveFactorContext tf, SyntaxNode node, string what)
    {
        var role = tf.GetRole(node.SyntaxTree, context.CancellationToken);
        if (role.Role is Role.Ignore or Role.Test)
        {
            return;
        }

        tf.Report(context.ReportDiagnostic, Descriptors.HardcodedListenAddress, node.GetLocation(), role, RuleLevel.Violation, what);
    }
}
