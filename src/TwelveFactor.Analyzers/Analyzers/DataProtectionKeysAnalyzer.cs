using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using TwelveFactor.Analyzers.Configuration;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Analyzers.Analyzers;

/// <summary>
/// TF0605 Data Protection keys not shared. Without PersistKeysTo*, every ASP.NET Core process
/// generates its own key ring, so a cookie or antiforgery token issued by one instance is rejected
/// by the next: sticky state that breaks factor VI. Reports AddDataProtection() calls (Violation)
/// when no PersistKeysTo* call (other than the machine-local registry) or KeyManagementOptions.XmlRepository
/// assignment exists in the project. When the app never calls AddDataProtection but uses a
/// feature that depends on it (cookies, session, antiforgery, Identity, MVC, Razor Pages,
/// Razor Components), reports the first such call as Advisory.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DataProtectionKeysAnalyzer : DiagnosticAnalyzer
{
    private const string DependencyInjectionNamespace = "Microsoft.Extensions.DependencyInjection";

    private static readonly HashSet<string> ImplicitConsumers = new(StringComparer.Ordinal)
    {
        "AddCookie", "AddSession", "AddAntiforgery", "AddIdentity", "AddDefaultIdentity", "AddRazorPages",
        "AddControllersWithViews", "AddMvc", "AddRazorComponents", "AddServerSideBlazor",
    };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Descriptors.DataProtectionKeys);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (start.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.DataProtection.IDataProtectionBuilder") == null)
            {
                return;
            }

            var tf = TwelveFactorContext.Create(start.Options, start.Compilation, start.CancellationToken);
            var state = new State();
            start.RegisterOperationAction(ctx => AnalyzeInvocation(ctx, tf, state), OperationKind.Invocation);
            start.RegisterOperationAction(ctx => AnalyzeAssignment(ctx, tf, state), OperationKind.SimpleAssignment);
            start.RegisterCompilationEndAction(ctx => Report(ctx, tf, state));
        });
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context, TwelveFactorContext tf, State state)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;
        var role = tf.GetRole(invocation.Syntax.SyntaxTree, context.CancellationToken);
        if (role.Role is Role.Ignore or Role.Test)
        {
            return;
        }

        if (method.Name == "AddDataProtection" && method.ContainingType.IsInNamespace(DependencyInjectionNamespace))
        {
            state.Calls.Add(new Call(invocation.Syntax.GetLocation(), role, "AddDataProtection() is called", explicitCall: true));
        }
        else if (method.Name.StartsWith("PersistKeysTo", StringComparison.Ordinal)
            && method.Parameters.Length > 0
            && method.Parameters[0].Type.IsType("Microsoft.AspNetCore.DataProtection", "IDataProtectionBuilder")
            && method.Name != "PersistKeysToRegistry")
        {
            state.Persisted = true;
        }
        else if (ImplicitConsumers.Contains(method.Name) && method.ContainingType.IsInNamespace(DependencyInjectionNamespace))
        {
            state.Calls.Add(new Call(invocation.Syntax.GetLocation(), role, $"{method.Name}() relies on ASP.NET Core Data Protection", explicitCall: false));
        }
    }

    private static void AnalyzeAssignment(OperationAnalysisContext context, TwelveFactorContext tf, State state)
    {
        var assignment = (ISimpleAssignmentOperation)context.Operation;
        if (assignment.Target is IPropertyReferenceOperation { Property: { Name: "XmlRepository" } property }
            && property.ContainingType.IsType("Microsoft.AspNetCore.DataProtection.KeyManagement", "KeyManagementOptions"))
        {
            state.Persisted = true;
        }
    }

    private static void Report(CompilationAnalysisContext context, TwelveFactorContext tf, State state)
    {
        if (state.Persisted)
        {
            return;
        }

        var calls = state.Calls.ToArray();
        var explicitCalls = calls.Where(c => c.ExplicitCall).ToArray();
        if (explicitCalls.Length > 0)
        {
            foreach (var call in explicitCalls)
            {
                tf.Report(context.ReportDiagnostic, Descriptors.DataProtectionKeys, call.Location, call.Role, RuleLevel.Violation, call.Description);
            }

            return;
        }

        var first = calls
            .OrderBy(c => c.Location.SourceTree?.FilePath, StringComparer.Ordinal)
            .ThenBy(c => c.Location.SourceSpan.Start)
            .FirstOrDefault();
        if (first != null)
        {
            tf.Report(context.ReportDiagnostic, Descriptors.DataProtectionKeys, first.Location, first.Role, RuleLevel.Advisory, first.Description);
        }
    }

    private sealed class State
    {
        private int _persisted;

        public ConcurrentBag<Call> Calls { get; } = new();

        public bool Persisted
        {
            get => Volatile.Read(ref _persisted) == 1;
            set => Interlocked.Exchange(ref _persisted, value ? 1 : 0);
        }
    }

    private sealed class Call
    {
        public Call(Location location, FileRole role, string description, bool explicitCall)
        {
            Location = location;
            Role = role;
            Description = description;
            ExplicitCall = explicitCall;
        }

        public Location Location { get; }

        public FileRole Role { get; }

        public string Description { get; }

        public bool ExplicitCall { get; }
    }
}
