using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;

namespace TwelveFactor.Analyzers.Tests.Infrastructure;

/// <summary>
/// Test harness over Microsoft.CodeAnalysis.Testing. Sources compile against the .NET 8 and
/// ASP.NET Core 8 reference assemblies; third-party libraries are stubbed with <see cref="Stubs"/>.
/// Sources use markup: <c>{|TF0301:"text"|}</c> expects a diagnostic on that span at the
/// rule's default severity, and <c>{|#0:text|}</c> marks a location for an explicit result.
/// </summary>
public sealed class AnalyzerTest<TAnalyzer> : CSharpAnalyzerTest<TAnalyzer, DefaultVerifier>
    where TAnalyzer : DiagnosticAnalyzer, new()
{
    public const string ConfigPath = "/repo/twelvefactor.json";

    public AnalyzerTest()
    {
        ReferenceAssemblies = TestReferences.AspNetCore80;
    }

    public static DiagnosticResult Diagnostic(string id) => CSharpAnalyzerVerifier<TAnalyzer, DefaultVerifier>.Diagnostic(id);

    /// <summary>A Review-level result: same rule, info severity.</summary>
    public static DiagnosticResult Review(string id) => Diagnostic(id).WithSeverity(DiagnosticSeverity.Info);

    public AnalyzerTest<TAnalyzer> WithSource(string path, string code)
    {
        TestState.Sources.Add((path, code));
        return this;
    }

    public AnalyzerTest<TAnalyzer> WithStubs(params string[] stubs)
    {
        for (int i = 0; i < stubs.Length; i++)
        {
            TestState.Sources.Add(($"/stubs/Stub{TestState.Sources.Count}_{i}.cs", stubs[i]));
        }

        return this;
    }

    public AnalyzerTest<TAnalyzer> WithConfig(string json)
    {
        TestState.AdditionalFiles.Add((ConfigPath, json));
        return this;
    }

    public AnalyzerTest<TAnalyzer> WithAdditionalFile(string path, string content)
    {
        TestState.AdditionalFiles.Add((path, content));
        return this;
    }

    public AnalyzerTest<TAnalyzer> WithProjectProperty(string name, string value)
    {
        TestState.AnalyzerConfigFiles.Add(("/.globalconfig", $"is_global = true\nbuild_property.{name} = {value}\n"));
        return this;
    }

    public AnalyzerTest<TAnalyzer> AsConsoleApp()
    {
        TestState.OutputKind = OutputKind.ConsoleApplication;
        return this;
    }

    public AnalyzerTest<TAnalyzer> Expect(params DiagnosticResult[] diagnostics)
    {
        ExpectedDiagnostics.AddRange(diagnostics);
        return this;
    }

    public static Task VerifyAsync(string source, params DiagnosticResult[] expected) =>
        new AnalyzerTest<TAnalyzer>().WithSource("/repo/src/App/Code.cs", source).Expect(expected).RunAsync();
}

public static class TestReferences
{
    public static readonly ReferenceAssemblies AspNetCore80 = ReferenceAssemblies.Net.Net80.AddPackages(
        ImmutableArray.Create(new PackageIdentity("Microsoft.AspNetCore.App.Ref", "8.0.0")));
}
