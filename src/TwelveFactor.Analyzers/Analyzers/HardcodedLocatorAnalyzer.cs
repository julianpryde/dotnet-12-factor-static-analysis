using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using TwelveFactor.Analyzers.Configuration;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Analyzers.Analyzers;

/// <summary>
/// TF0401 Hardcoded locators. Flags constant connection strings, hosts and URLs passed to the
/// backing-service clients listed in Resources/sinks.json, such as SqlConnection, UseSqlServer,
/// ConnectionMultiplexer.Connect, SmtpClient and HttpClient.BaseAddress.
/// Skips test and ignore roles. EF Core's <c>"Name=ConnectionStrings:X"</c> form reads from
/// configuration, so it is allowed.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class HardcodedLocatorAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Descriptors.HardcodedLocator);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var sinksByType = new Dictionary<INamedTypeSymbol, List<Sink>>(SymbolEqualityComparer.Default);
            foreach (var sink in SinkCatalog.All)
            {
                var type = start.Compilation.GetTypeByMetadataName(sink.Type);
                if (type == null)
                {
                    continue;
                }

                if (!sinksByType.TryGetValue(type, out var list))
                {
                    sinksByType[type] = list = new List<Sink>();
                }

                list.Add(sink);
            }

            if (sinksByType.Count == 0)
            {
                return;
            }

            var tf = TwelveFactorContext.Create(start.Options, start.Compilation, start.CancellationToken);
            start.RegisterOperationAction(ctx => AnalyzeCall(ctx, tf, sinksByType), OperationKind.Invocation, OperationKind.ObjectCreation);
            start.RegisterOperationAction(ctx => AnalyzeAssignment(ctx, tf, sinksByType), OperationKind.SimpleAssignment);
        });
    }

    private static void AnalyzeCall(OperationAnalysisContext context, TwelveFactorContext tf, Dictionary<INamedTypeSymbol, List<Sink>> sinksByType)
    {
        IMethodSymbol? method;
        ImmutableArray<IArgumentOperation> arguments;
        switch (context.Operation)
        {
            case IInvocationOperation invocation:
                method = invocation.TargetMethod;
                arguments = invocation.Arguments;
                break;
            case IObjectCreationOperation creation:
                method = creation.Constructor;
                arguments = creation.Arguments;
                break;
            default:
                return;
        }

        if (method == null || !TryGetSinks(method.ContainingType, sinksByType, out var sinks))
        {
            return;
        }

        foreach (var sink in sinks)
        {
            if (sink.IsProperty || sink.Member != method.Name)
            {
                continue;
            }

            foreach (var argument in arguments)
            {
                if (argument.Parameter == null
                    || !sink.Parameters.Contains(argument.Parameter.Name)
                    || !argument.Value.TryGetConstantString(out string value)
                    || IsAllowed(value))
                {
                    continue;
                }

                string target = method.MethodKind == MethodKind.Constructor
                    ? $"{method.ContainingType.Name}({argument.Parameter.Name})"
                    : $"{method.Name}({argument.Parameter.Name})";
                Report(context, tf, argument.Value.Syntax, target, sink.Service);
            }
        }
    }

    private static void AnalyzeAssignment(OperationAnalysisContext context, TwelveFactorContext tf, Dictionary<INamedTypeSymbol, List<Sink>> sinksByType)
    {
        var assignment = (ISimpleAssignmentOperation)context.Operation;
        if (assignment.Target is not IPropertyReferenceOperation { Property: var property }
            || !TryGetSinks(property.ContainingType, sinksByType, out var sinks))
        {
            return;
        }

        foreach (var sink in sinks)
        {
            if (sink.IsProperty
                && sink.Member == property.Name
                && assignment.Value.TryGetConstantString(out string value)
                && !IsAllowed(value))
            {
                Report(context, tf, assignment.Value.Syntax, $"{property.ContainingType.Name}.{property.Name}", sink.Service);
                return;
            }
        }
    }

    private static void Report(OperationAnalysisContext context, TwelveFactorContext tf, SyntaxNode node, string target, string service)
    {
        var role = tf.GetRole(node.SyntaxTree, context.CancellationToken);
        if (role.Role is Role.Ignore or Role.Test)
        {
            return;
        }

        tf.Report(context.ReportDiagnostic, Descriptors.HardcodedLocator, node.GetLocation(), role, RuleLevel.Violation, target, service);
    }

    private static bool TryGetSinks(INamedTypeSymbol? type, Dictionary<INamedTypeSymbol, List<Sink>> sinksByType, out List<Sink> sinks)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            if (sinksByType.TryGetValue(current.OriginalDefinition, out sinks!))
            {
                return true;
            }
        }

        sinks = null!;
        return false;
    }

    private static bool IsAllowed(string value)
    {
        string v = value.Trim();
        return v.Length == 0
            || v.StartsWith("Name=", StringComparison.OrdinalIgnoreCase)
            || v.IndexOf(":memory:", StringComparison.OrdinalIgnoreCase) >= 0
            || v.IndexOf("Mode=Memory", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
