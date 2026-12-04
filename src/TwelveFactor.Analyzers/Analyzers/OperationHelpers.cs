using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace TwelveFactor.Analyzers.Analyzers;

internal static class OperationHelpers
{
    /// <summary>
    /// Where to report a call: from the method name to the closing parenthesis, so a finding in a
    /// fluent chain such as <c>new LoggerConfiguration().WriteTo.Console().WriteTo.File(...)</c>
    /// underlines <c>File(...)</c> rather than the whole chain.
    /// </summary>
    public static Location GetReportLocation(this IOperation operation)
    {
        var syntax = operation.Syntax;
        if (syntax is InvocationExpressionSyntax invocation)
        {
            SimpleNameSyntax? name = invocation.Expression switch
            {
                MemberAccessExpressionSyntax member => member.Name,
                MemberBindingExpressionSyntax binding => binding.Name,
                _ => null,
            };

            if (name != null)
            {
                return Location.Create(syntax.SyntaxTree, TextSpan.FromBounds(name.SpanStart, invocation.Span.End));
            }
        }

        return syntax.GetLocation();
    }

    public static IOperation WalkDownConversions(this IOperation operation)
    {
        while (operation is IConversionOperation conversion)
        {
            operation = conversion.Operand;
        }

        return operation;
    }

    /// <summary>The first ancestor that is not a conversion, and the child it was reached through.</summary>
    public static IOperation? ParentSkippingConversions(this IOperation operation, out IOperation child)
    {
        child = operation;
        var parent = operation.Parent;
        while (parent is IConversionOperation)
        {
            child = parent;
            parent = parent.Parent;
        }

        return parent;
    }

    /// <summary>
    /// A compile-time constant string, including const fields, constant concatenations and
    /// <c>new Uri("...")</c>, which is how literal URLs usually reach APIs that take a Uri.
    /// </summary>
    public static bool TryGetConstantString(this IOperation operation, out string value)
    {
        operation = operation.WalkDownConversions();
        if (operation.ConstantValue.HasValue && operation.ConstantValue.Value is string s)
        {
            value = s;
            return true;
        }

        if (operation is IObjectCreationOperation creation
            && creation.Type.IsType("System", "Uri")
            && creation.Arguments.Length > 0
            && creation.Arguments[0].Value.TryGetConstantString(out s))
        {
            value = s;
            return true;
        }

        value = string.Empty;
        return false;
    }

    public static bool TryGetConstantInt(this IOperation operation, out int value)
    {
        operation = operation.WalkDownConversions();
        if (operation.ConstantValue.HasValue && operation.ConstantValue.Value is int i)
        {
            value = i;
            return true;
        }

        value = 0;
        return false;
    }

    public static bool IsType(this ITypeSymbol? type, string containingNamespace, string name) =>
        type != null && type.Name == name && type.ContainingNamespace?.ToDisplayString() == containingNamespace;

    public static bool IsInNamespace(this ISymbol? symbol, string containingNamespace) =>
        symbol?.ContainingNamespace?.ToDisplayString() == containingNamespace;

    public static bool IsInNamespaceOrChild(this ISymbol? symbol, string rootNamespace)
    {
        string? ns = symbol?.ContainingNamespace?.ToDisplayString();
        return ns != null && (ns == rootNamespace || ns.StartsWith(rootNamespace + ".", StringComparison.Ordinal));
    }

    /// <summary>True when the type or one of its base types is <paramref name="containingNamespace"/>.<paramref name="name"/>.</summary>
    public static bool InheritsFromOrIs(this ITypeSymbol? type, string containingNamespace, string name)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            if (current.IsType(containingNamespace, name))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The argument bound to a parameter, by parameter name.</summary>
    public static IArgumentOperation? GetArgument(this IInvocationOperation invocation, string parameterName) =>
        invocation.Arguments.FirstOrDefault(a => a.Parameter?.Name == parameterName);

    public static IArgumentOperation? GetArgument(this IObjectCreationOperation creation, string parameterName) =>
        creation.Arguments.FirstOrDefault(a => a.Parameter?.Name == parameterName);

    /// <summary>
    /// The values passed to an argument: the elements of a params array, or the single value.
    /// </summary>
    public static IEnumerable<IOperation> ArgumentValues(this IArgumentOperation argument)
    {
        if (argument.ArgumentKind == ArgumentKind.ParamArray
            && argument.Value.WalkDownConversions() is IArrayCreationOperation { Initializer: { } initializer })
        {
            return initializer.ElementValues;
        }

        return new[] { argument.Value };
    }

    /// <summary>
    /// True when <paramref name="predicate"/> matches the operation or anything inside it, following
    /// locals back to their initializers (two levels deep), so
    /// <c>var pid = Environment.ProcessId; File.WriteAllText(path, pid.ToString())</c> is seen.
    /// </summary>
    public static bool Contains(this IOperation operation, Func<IOperation, bool> predicate, int localDepth = 2)
    {
        foreach (var node in operation.DescendantsAndSelf())
        {
            if (predicate(node))
            {
                return true;
            }

            if (localDepth > 0 && node is ILocalReferenceOperation local)
            {
                var initializer = FindInitializer(local);
                if (initializer != null && initializer.Contains(predicate, localDepth - 1))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static IOperation? FindInitializer(ILocalReferenceOperation reference)
    {
        var model = reference.SemanticModel;
        if (model == null)
        {
            return null;
        }

        foreach (var syntaxReference in reference.Local.DeclaringSyntaxReferences)
        {
            if (syntaxReference.SyntaxTree != model.SyntaxTree)
            {
                continue;
            }

            if (model.GetOperation(syntaxReference.GetSyntax()) is IVariableDeclaratorOperation declarator)
            {
                return declarator.Initializer?.Value ?? declarator.GetVariableInitializer()?.Value;
            }
        }

        return null;
    }
}
