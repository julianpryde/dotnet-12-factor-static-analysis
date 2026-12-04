using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using TwelveFactor.Analyzers.Configuration;
using TwelveFactor.Analyzers.Files;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Analyzers.Analyzers;

/// <summary>
/// TF0301 Secrets in code. Flags string literals that are credentials: connection strings with a
/// password or key, URLs with a password, known token formats, and high-entropy values given to
/// something named like a credential (a parameter, property, field, variable or settings key).
/// Applies to every role except ignore, tests included: a fake-looking secret in a test is still
/// a secret in the repository.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SecretsInCodeAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Descriptors.SecretsInCode);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var tf = TwelveFactorContext.Create(start.Options, start.Compilation, start.CancellationToken);
            start.RegisterOperationAction(ctx => AnalyzeLiteral(ctx, tf), OperationKind.Literal);
        });
    }

    private static void AnalyzeLiteral(OperationAnalysisContext context, TwelveFactorContext tf)
    {
        var literal = (ILiteralOperation)context.Operation;
        if (literal.ConstantValue.Value is not string value || value.Length < 4)
        {
            return;
        }

        var role = tf.GetRole(literal.Syntax.SyntaxTree, context.CancellationToken);
        if (role.Role == Role.Ignore)
        {
            return;
        }

        string? reason = SecretDetector.DescribeSecret(value);
        if (reason == null)
        {
            string? name = TargetName(literal);
            if (name != null
                && SecretDetector.IsCredentialName(name, out bool passwordLike)
                && SecretDetector.LooksLikeCredentialValue(value, passwordLike))
            {
                reason = $"is assigned to '{name}' and looks like a credential";
            }
        }

        if (reason != null)
        {
            tf.Report(context.ReportDiagnostic, Descriptors.SecretsInCode, literal.Syntax.GetLocation(), role, RuleLevel.Violation, reason);
        }
    }

    /// <summary>The name of whatever receives the literal: a parameter, member, local, indexer key or dictionary key.</summary>
    private static string? TargetName(IOperation literal)
    {
        var parent = literal.ParentSkippingConversions(out var child);
        switch (parent)
        {
            case IArgumentOperation argument:
                // dictionary.Add("ApiKey", "...") and collection initializers { { "ApiKey", "..." } }
                if (argument.Parent is IInvocationOperation { TargetMethod.Name: "Add", Arguments.Length: 2 } add
                    && add.Arguments[1] == argument
                    && add.Arguments[0].Value.TryGetConstantString(out string key))
                {
                    return key;
                }

                return argument.Parameter?.Name;
            case IVariableInitializerOperation { Parent: IVariableDeclaratorOperation declarator }:
                return declarator.Symbol.Name;
            case IFieldInitializerOperation field:
                return field.InitializedFields.FirstOrDefault()?.Name;
            case IPropertyInitializerOperation property:
                return property.InitializedProperties.FirstOrDefault()?.Name;
            case ISimpleAssignmentOperation assignment when assignment.Value == child:
                return assignment.Target switch
                {
                    // settings["Stripe:ApiKey"] = "..." and { ["ApiKey"] = "..." }
                    IPropertyReferenceOperation { Property.IsIndexer: true } indexer
                        when indexer.Arguments.Length == 1 && indexer.Arguments[0].Value.TryGetConstantString(out string indexKey) => indexKey,
                    IMemberReferenceOperation member => member.Member.Name,
                    ILocalReferenceOperation local => local.Local.Name,
                    IParameterReferenceOperation parameter => parameter.Parameter.Name,
                    _ => null,
                };
            default:
                return null;
        }
    }
}
