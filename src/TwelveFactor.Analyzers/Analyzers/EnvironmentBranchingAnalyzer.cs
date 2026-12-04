using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using TwelveFactor.Analyzers.Configuration;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Analyzers.Analyzers;

/// <summary>
/// TF0304 Branching on environment name. Flags IsDevelopment/IsProduction/IsStaging/IsEnvironment,
/// comparisons of EnvironmentName, and reads of ASPNETCORE_ENVIRONMENT or DOTNET_ENVIRONMENT,
/// outside the roles listed in environmentChecks.allowedIn (host by default).
/// Role-dependent: reports Review unless the file's role was supplied by a human.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EnvironmentBranchingAnalyzer : DiagnosticAnalyzer
{
    private static readonly HashSet<string> EnvironmentMethods = new(StringComparer.Ordinal)
    {
        "IsDevelopment", "IsProduction", "IsStaging", "IsEnvironment",
    };

    private static readonly HashSet<string> HostingNamespaces = new(StringComparer.Ordinal)
    {
        "Microsoft.Extensions.Hosting", "Microsoft.AspNetCore.Hosting",
    };

    private static readonly HashSet<string> EnvironmentVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT",
    };

    private static readonly HashSet<string> ConfigurationKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT", "environment",
    };

    private static readonly HashSet<string> ComparisonMethods = new(StringComparer.Ordinal)
    {
        "Equals", "StartsWith", "EndsWith", "Contains", "CompareTo", "Compare",
    };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Descriptors.EnvironmentBranching);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var tf = TwelveFactorContext.Create(start.Options, start.Compilation, start.CancellationToken);
            start.RegisterOperationAction(ctx => AnalyzeInvocation(ctx, tf), OperationKind.Invocation);
            start.RegisterOperationAction(ctx => AnalyzePropertyReference(ctx, tf), OperationKind.PropertyReference);
        });
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context, TwelveFactorContext tf)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;

        if (EnvironmentMethods.Contains(method.Name) && IsHostingType(method.ContainingType))
        {
            Report(context, tf, method.Name + "()");
            return;
        }

        if (method.Name == "GetEnvironmentVariable"
            && method.ContainingType.IsType("System", "Environment")
            && invocation.Arguments.Length > 0
            && invocation.Arguments[0].Value.TryGetConstantString(out string variable)
            && EnvironmentVariables.Contains(variable))
        {
            Report(context, tf, $"Environment.GetEnvironmentVariable(\"{variable}\")");
            return;
        }

        if (method.Name == "GetValue"
            && method.ContainingType.IsInNamespace("Microsoft.Extensions.Configuration")
            && invocation.Arguments.Length > 1
            && invocation.Arguments[1].Value.TryGetConstantString(out string key)
            && ConfigurationKeys.Contains(key))
        {
            Report(context, tf, $"GetValue(\"{key}\")");
        }
    }

    private static void AnalyzePropertyReference(OperationAnalysisContext context, TwelveFactorContext tf)
    {
        var reference = (IPropertyReferenceOperation)context.Operation;
        var property = reference.Property;

        if (property.Name == "EnvironmentName" && IsHostingType(property.ContainingType) && IsCompared(reference))
        {
            Report(context, tf, "EnvironmentName");
            return;
        }

        if (property.IsIndexer
            && property.ContainingType.IsInNamespace("Microsoft.Extensions.Configuration")
            && reference.Arguments.Length == 1
            && reference.Arguments[0].Value.TryGetConstantString(out string key)
            && ConfigurationKeys.Contains(key))
        {
            Report(context, tf, $"configuration[\"{key}\"]");
        }
    }

    private static void Report(OperationAnalysisContext context, TwelveFactorContext tf, string what)
    {
        var role = tf.GetRole(context.Operation.Syntax.SyntaxTree, context.CancellationToken);
        if (role.Role is Role.Ignore or Role.Test)
        {
            return;
        }

        var allowed = tf.Config?.EnvironmentChecksAllowedIn ?? new[] { Role.Host };
        if (allowed.Contains(role.Role))
        {
            return;
        }

        var level = tf.RoleDependentLevel(RuleLevel.Violation, role);
        tf.Report(context.ReportDiagnostic, Descriptors.EnvironmentBranching, context.Operation.Syntax.GetLocation(), role, level, what, FileRole.Describe(role.Role));
    }

    private static bool IsHostingType(INamedTypeSymbol? type)
    {
        string? ns = type?.ContainingNamespace?.ToDisplayString();
        return ns != null && HostingNamespaces.Contains(ns);
    }

    /// <summary>True when the value is compared: ==, !=, is, switch, or a call such as Equals.</summary>
    private static bool IsCompared(IOperation operation)
    {
        var parent = operation.ParentSkippingConversions(out var child);
        return parent switch
        {
            IBinaryOperation binary => binary.OperatorKind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals,
            IIsPatternOperation => true,
            ISwitchOperation => true,
            ISwitchExpressionOperation switchExpression => switchExpression.Value == child,
            IInvocationOperation invocation => invocation.Instance == child && ComparisonMethods.Contains(invocation.TargetMethod.Name),
            IArgumentOperation { Parent: IInvocationOperation invocation } => ComparisonMethods.Contains(invocation.TargetMethod.Name),
            _ => false,
        };
    }
}
