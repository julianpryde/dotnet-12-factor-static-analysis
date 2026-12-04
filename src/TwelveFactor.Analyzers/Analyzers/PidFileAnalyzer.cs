using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using TwelveFactor.Analyzers.Configuration;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Analyzers.Analyzers;

/// <summary>
/// TF0801 PID files and daemonizing. Factor VIII says twelve-factor processes "should never
/// daemonize or write PID files". Flags: writing a process ID to a file, *.pid paths given to
/// System.IO, relaunching the app's own executable, nohup/setsid launchers, and P/Invoke of
/// fork, vfork, setsid or daemon.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PidFileAnalyzer : DiagnosticAnalyzer
{
    private static readonly HashSet<string> FileWriteMethods = new(StringComparer.Ordinal)
    {
        "WriteAllText", "WriteAllTextAsync", "WriteAllLines", "WriteAllLinesAsync", "AppendAllText", "AppendAllTextAsync",
        "AppendAllLines", "AppendAllLinesAsync", "WriteAllBytes", "WriteAllBytesAsync",
    };

    private static readonly HashSet<string> WriterMethods = new(StringComparer.Ordinal)
    {
        "Write", "WriteLine", "WriteAsync", "WriteLineAsync",
    };

    private static readonly HashSet<string> DaemonLaunchers = new(StringComparer.OrdinalIgnoreCase)
    {
        "nohup", "setsid", "daemon", "daemonize", "start-stop-daemon", "disown",
    };

    private static readonly HashSet<string> DaemonFunctions = new(StringComparer.Ordinal)
    {
        "fork", "vfork", "setsid", "daemon",
    };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Descriptors.PidFiles);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var tf = TwelveFactorContext.Create(start.Options, start.Compilation, start.CancellationToken);
            start.RegisterOperationAction(ctx => AnalyzeInvocation(ctx, tf), OperationKind.Invocation);
            start.RegisterOperationAction(ctx => AnalyzeCreation(ctx, tf), OperationKind.ObjectCreation);
            start.RegisterOperationAction(ctx => AnalyzeAssignment(ctx, tf), OperationKind.SimpleAssignment);
            start.RegisterSymbolAction(ctx => AnalyzeMethod(ctx, tf), SymbolKind.Method);
        });
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context, TwelveFactorContext tf)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;
        var type = method.ContainingType;

        if (type.IsType("System.Diagnostics", "Process") && method.Name == "Start")
        {
            var fileName = invocation.GetArgument("fileName");
            if (fileName != null && DescribeLaunch(fileName.Value) is { } launch)
            {
                Report(context, tf, invocation, launch);
            }

            return;
        }

        bool isFileClass = type.IsType("System.IO", "File");
        bool writesFile = (isFileClass && FileWriteMethods.Contains(method.Name))
            || (WriterMethods.Contains(method.Name) && invocation.Instance?.Type.InheritsFromOrIs("System.IO", "StreamWriter") == true);
        if (writesFile && invocation.Arguments.Any(a => a.Value.Contains(IsProcessId)))
        {
            Report(context, tf, invocation, "Writing the process ID to a file creates a PID file");
            return;
        }

        if (isFileClass && invocation.Arguments.Any(a => HasPidPath(a.Value)))
        {
            Report(context, tf, invocation, "A *.pid path is a PID file");
        }
    }

    private static void AnalyzeCreation(OperationAnalysisContext context, TwelveFactorContext tf)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        var type = creation.Type;
        bool opensFile = type.IsType("System.IO", "FileStream") || type.IsType("System.IO", "StreamWriter") || type.IsType("System.IO", "FileInfo");
        if (opensFile && creation.Arguments.Any(a => HasPidPath(a.Value)))
        {
            Report(context, tf, creation, "A *.pid path is a PID file");
            return;
        }

        if (type.IsType("System.Diagnostics", "ProcessStartInfo")
            && creation.GetArgument("fileName") is { } fileName
            && DescribeLaunch(fileName.Value) is { } launch)
        {
            Report(context, tf, creation, launch);
        }
    }

    private static void AnalyzeAssignment(OperationAnalysisContext context, TwelveFactorContext tf)
    {
        var assignment = (ISimpleAssignmentOperation)context.Operation;
        if (assignment.Target is IPropertyReferenceOperation { Property.Name: "FileName" } property
            && property.Property.ContainingType.IsType("System.Diagnostics", "ProcessStartInfo")
            && DescribeLaunch(assignment.Value) is { } launch)
        {
            Report(context, tf, assignment, launch);
        }
    }

    private static void AnalyzeMethod(SymbolAnalysisContext context, TwelveFactorContext tf)
    {
        var method = (IMethodSymbol)context.Symbol;
        string? entryPoint = null;
        var dllImport = method.GetDllImportData();
        if (dllImport != null)
        {
            entryPoint = dllImport.EntryPointName ?? method.Name;
        }
        else
        {
            var libraryImport = method.GetAttributes().FirstOrDefault(a => a.AttributeClass.IsType("System.Runtime.InteropServices", "LibraryImportAttribute"));
            if (libraryImport != null)
            {
                entryPoint = libraryImport.NamedArguments.FirstOrDefault(n => n.Key == "EntryPoint").Value.Value as string ?? method.Name;
            }
        }

        if (entryPoint == null || !DaemonFunctions.Contains(entryPoint))
        {
            return;
        }

        foreach (var location in method.Locations.Where(l => l.IsInSource))
        {
            var role = tf.GetRole(location.SourceTree!, context.CancellationToken);
            if (role.Role is Role.Ignore or Role.Test)
            {
                continue;
            }

            tf.Report(context.ReportDiagnostic, Descriptors.PidFiles, location, role, RuleLevel.Violation, $"Calling {entryPoint}() detaches the process from its manager");
        }
    }

    /// <summary>Describes a launch that daemonizes or relaunches the app itself, or returns null.</summary>
    private static string? DescribeLaunch(IOperation fileName)
    {
        if (fileName.TryGetConstantString(out string program))
        {
            string name = program.Replace('\\', '/');
            name = name.Substring(name.LastIndexOf('/') + 1);
            return DaemonLaunchers.Contains(name) ? $"Launching through '{name}' daemonizes the process" : null;
        }

        return fileName.Contains(IsOwnExecutable) ? "Relaunching the app's own executable daemonizes or self-supervises it" : null;
    }

    private static bool IsProcessId(IOperation operation) =>
        operation is IPropertyReferenceOperation { Property: var property }
        && ((property.Name == "ProcessId" && property.ContainingType.IsType("System", "Environment"))
            || (property.Name == "Id" && property.ContainingType.IsType("System.Diagnostics", "Process")));

    private static bool IsOwnExecutable(IOperation operation) => operation switch
    {
        IPropertyReferenceOperation { Property: var p } =>
            (p.Name == "ProcessPath" && p.ContainingType.IsType("System", "Environment"))
            || (p.Name == "FileName" && p.ContainingType.IsType("System.Diagnostics", "ProcessModule"))
            || (p.Name == "Location" && p.ContainingType.IsType("System.Reflection", "Assembly")),
        IInvocationOperation { TargetMethod: var m } =>
            m.Name == "GetCommandLineArgs" && m.ContainingType.IsType("System", "Environment"),
        _ => false,
    };

    /// <summary>
    /// True when an argument is or contains a *.pid path, for example inside Path.Combine. Follows a
    /// string local back to its initializer, but not other locals, so <c>new StreamWriter(stream)</c>
    /// is not blamed for the FileStream that was already reported.
    /// </summary>
    private static bool HasPidPath(IOperation argument) =>
        argument.Contains(IsPidPath, localDepth: 0)
        || (argument.WalkDownConversions() is ILocalReferenceOperation { Local.Type.SpecialType: SpecialType.System_String }
            && argument.Contains(IsPidPath, localDepth: 1));

    /// <summary>A constant string naming a *.pid file.</summary>
    private static bool IsPidPath(IOperation value) =>
        value is ILiteralOperation or IFieldReferenceOperation or ILocalReferenceOperation
        && value.ConstantValue.HasValue
        && value.ConstantValue.Value is string path
        && path.Trim().EndsWith(".pid", StringComparison.OrdinalIgnoreCase);

    private static void Report(OperationAnalysisContext context, TwelveFactorContext tf, IOperation operation, string what)
    {
        var role = tf.GetRole(operation.Syntax.SyntaxTree, context.CancellationToken);
        if (role.Role is Role.Ignore or Role.Test)
        {
            return;
        }

        tf.Report(context.ReportDiagnostic, Descriptors.PidFiles, operation.GetReportLocation(), role, RuleLevel.Violation, what);
    }
}
