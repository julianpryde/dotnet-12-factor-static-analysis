using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using TwelveFactor.Analyzers.Configuration;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Analyzers.Analyzers;

/// <summary>
/// TF1101 File log sinks, code half. Factor XI: the app "should not attempt to write to or manage
/// logfiles". Flags Serilog File/RollingFile sinks, NLog file targets, log4net file appenders,
/// Microsoft.Extensions.Logging AddFile and AddEventLog, EventLog writes and file trace listeners.
/// The logging-config half lives in <see cref="FilesAnalyzer"/>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FileLogSinkAnalyzer : DiagnosticAnalyzer
{
    private static readonly HashSet<string> SerilogSinkConfigurations = new(StringComparer.Ordinal)
    {
        "LoggerSinkConfiguration", "LoggerAuditSinkConfiguration",
    };

    private static readonly string[] FileTraceListeners = { "TextWriterTraceListener", "EventLogTraceListener" };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Descriptors.FileLogSinks);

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
        string? what = Describe(invocation.TargetMethod);
        if (what != null)
        {
            Report(context, tf, what);
        }
    }

    private static string? Describe(IMethodSymbol method)
    {
        var type = method.ContainingType;
        var firstParameterType = method.Parameters.Length > 0 ? method.Parameters[0].Type : null;

        switch (method.Name)
        {
            case "File" or "RollingFile"
                when type.IsInNamespaceOrChild("Serilog")
                     && firstParameterType != null
                     && SerilogSinkConfigurations.Contains(firstParameterType.Name)
                     && firstParameterType.IsInNamespaceOrChild("Serilog"):
                return $"The Serilog {method.Name} sink writes log files";

            case "WriteToFile" when type.IsInNamespaceOrChild("NLog"):
                return "NLog WriteToFile writes log files";

            case "AddFile"
                when firstParameterType.IsType("Microsoft.Extensions.Logging", "ILoggingBuilder")
                     || firstParameterType.IsType("Microsoft.Extensions.Logging", "ILoggerFactory"):
                return "AddFile adds a logging provider that writes log files";

            case "AddEventLog" when type.IsInNamespace("Microsoft.Extensions.Logging"):
                return "AddEventLog routes logs to the Windows Event Log";

            case "WriteEntry" or "WriteEvent" when type.IsType("System.Diagnostics", "EventLog"):
                return $"EventLog.{method.Name} writes to the Windows Event Log";

            default:
                return null;
        }
    }

    private static void AnalyzeCreation(OperationAnalysisContext context, TwelveFactorContext tf)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        var type = creation.Type;
        string? what = null;

        if (type.InheritsFromOrIs("NLog.Targets", "FileTarget"))
        {
            what = $"The NLog {type!.Name} writes log files";
        }
        else if (type.InheritsFromOrIs("NLog.Targets", "EventLogTarget"))
        {
            what = "The NLog EventLogTarget routes logs to the Windows Event Log";
        }
        else if (type.InheritsFromOrIs("log4net.Appender", "FileAppender") || type.InheritsFromOrIs("log4net.Appender", "EventLogAppender"))
        {
            what = $"The log4net {type!.Name} writes logs outside stdout";
        }
        else if (FileTraceListeners.Any(name => type.InheritsFromOrIs("System.Diagnostics", name))
            && !type.InheritsFromOrIs("System.Diagnostics", "ConsoleTraceListener")
            && !creation.Arguments.Any(a => a.Value.Contains(IsStandardStream, localDepth: 0)))
        {
            what = $"The {type!.Name} writes logs outside stdout";
        }

        if (what != null)
        {
            Report(context, tf, what);
        }
    }

    /// <summary>Console.Out, Console.Error and Console.OpenStandardOutput/Error are the standard streams.</summary>
    private static bool IsStandardStream(IOperation operation) => operation switch
    {
        IPropertyReferenceOperation { Property: var p } => p.ContainingType.IsType("System", "Console") && p.Name is "Out" or "Error",
        IInvocationOperation { TargetMethod: var m } => m.ContainingType.IsType("System", "Console") && m.Name is "OpenStandardOutput" or "OpenStandardError",
        _ => false,
    };

    private static void Report(OperationAnalysisContext context, TwelveFactorContext tf, string what)
    {
        var role = tf.GetRole(context.Operation.Syntax.SyntaxTree, context.CancellationToken);
        if (role.Role is Role.Ignore or Role.Test)
        {
            return;
        }

        tf.Report(context.ReportDiagnostic, Descriptors.FileLogSinks, context.Operation.Syntax.GetLocation(), role, RuleLevel.Violation, what);
    }
}
