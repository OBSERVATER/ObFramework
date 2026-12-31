using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using ObFramework.Generator.Integrated.CDE;

namespace ObFramework.Test.Generator;

/// <summary>Result of running the CDE and engine binding generators over an in-memory C#9 compilation.</summary>
internal sealed class BindingCompilation
{
    public Compilation UpdatedCompilation { get; init; } = null!;

    public ImmutableArray<Diagnostic> GeneratorDiagnostics { get; init; }

    public EmitResult? EmitResult { get; init; }

    public Assembly? Assembly { get; init; }

    internal ImmutableArray<GeneratedSourceResult> Generated { get; init; }
}

internal static class BindingTestHarness
{
    private static readonly CSharpParseOptions CSharp9 = new(LanguageVersion.CSharp9);

    // Roslyn references and syntax trees are immutable. Each exercise still has its own
    // compilation and assembly so static state never leaks between scenarios.
    private static readonly MetadataReference[] References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Append(typeof(ObFramework.Core.IArchitecture).Assembly.Location)
        .Append(typeof(ObFramework.Plugins.UI.AUIView).Assembly.Location)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Select(path => MetadataReference.CreateFromFile(path))
        .ToArray();

    private static readonly SyntaxTree UnitySurface = CSharpSyntaxTree.ParseText(UnityBindingTestHarness.SurfaceSource, CSharp9);

    public static BindingCompilation Generate(string engine, string source, bool emit = true,
        bool nullable = false, params string[] additionalSources)
    {
        return Generate(engine, CreateCompilation(engine, source, nullable, additionalSources), emit);
    }

    internal static CSharpCompilation CreateCompilation(string engine, string source, bool nullable = false,
        params string[] additionalSources)
    {
        var trees = additionalSources.Prepend(source).Select(text => CSharpSyntaxTree.ParseText(text, CSharp9));
        if (engine == "Unity") trees = trees.Prepend(UnitySurface);
        return CSharpCompilation.Create(
            $"{engine}Binding_{Guid.NewGuid():N}", trees, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: nullable ? NullableContextOptions.Enable : NullableContextOptions.Disable));
    }

    internal static BindingCompilation Generate(string engine, CSharpCompilation compilation, bool emit = true)
    {
        (IIncrementalGenerator view, IIncrementalGenerator events) generators = engine switch
        {
            "Unity" => (new ObFramework.Generator.Unity.ViewBindingGenerator(), new ObFramework.Generator.Unity.UIComponentEventGenerator()),
            "Godot" => (new ObFramework.Generator.Godot.ViewBindingGenerator(), new ObFramework.Generator.Godot.UIComponentEventGenerator()),
            "UnrealSharp" => (new ObFramework.Generator.UnrealSharp.ViewBindingGenerator(), new ObFramework.Generator.UnrealSharp.UIComponentEventGenerator()),
            _ => throw new ArgumentOutOfRangeException(nameof(engine), engine, "Unsupported binding engine")
        };
        // The generators cannot see one another's output. Emit their combined result.
        var driver = CSharpGeneratorDriver.Create(
            new[] { generators.view.AsSourceGenerator(), generators.events.AsSourceGenerator(), new CdeGenerator().AsSourceGenerator() },
            parseOptions: CSharp9);
        var run = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        using var stream = emit ? new MemoryStream() : null;
        var result = stream == null ? null : output.Emit(stream);
        return new BindingCompilation
        {
            UpdatedCompilation = output,
            GeneratorDiagnostics = diagnostics,
            Generated = run.GetRunResult().Results.SelectMany(r => r.GeneratedSources).ToImmutableArray(),
            EmitResult = result,
            Assembly = result?.Success == true ? Assembly.Load(stream!.ToArray()) : null,
        };
    }

    public static void Run(string engine, string source, string typeName, params string[] additionalSources)
    {
        var sample = Compile(engine, source, additionalSources);
        RunExercise(sample, typeName);
    }

    public static BindingCompilation Compile(string engine, string source, params string[] additionalSources)
    {
        var sample = Generate(engine, source, additionalSources: additionalSources);
        Assert.That(sample.GeneratorDiagnostics, Is.Empty, FormatDiagnostics(sample.GeneratorDiagnostics));
        Assert.That(sample.EmitResult!.Success, Is.True, FormatDiagnostics(sample.EmitResult.Diagnostics));
        AssertNoReflection(sample);
        return sample;
    }

    private static void AssertNoReflection(BindingCompilation sample)
    {
        foreach (var generated in sample.Generated)
        {
            var model = sample.UpdatedCompilation.GetSemanticModel(generated.SyntaxTree);
            foreach (var call in generated.SyntaxTree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (model.GetSymbolInfo(call).Symbol is not IMethodSymbol method) continue;
                var owner = method.ContainingType;
                if (owner?.ContainingNamespace?.ToDisplayString() == "System.Reflection" ||
                    owner?.ToDisplayString() == "System.Activator" ||
                    owner?.ToDisplayString() == "System.Type" && method.Name is "GetProperty" or "GetField" or "GetMethod" or "InvokeMember")
                    Assert.Fail($"Generated binding uses reflection at {call.GetLocation()}: {method}");
            }
        }
    }

    public static Diagnostic AssertError(string engine, string source, string expectedId, string marker, params string[] additionalSources)
    {
        var diagnostics = Generate(engine, source, emit: false, additionalSources: additionalSources).GeneratorDiagnostics;
        Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { expectedId }), FormatDiagnostics(diagnostics));
        var error = diagnostics.Single();
        Assert.That(error.Severity, Is.EqualTo(DiagnosticSeverity.Error));
        Assert.That(source[error.Location.SourceSpan.Start..], Does.StartWith(marker), error.ToString());
        return error;
    }

    public static void AssertFieldErrors(string engine, string source, params (string Id, string Field)[] expected)
    {
        var errors = Generate(engine, source, emit: false).GeneratorDiagnostics;
        var syntax = CSharpSyntaxTree.ParseText(source, CSharp9).GetRoot();
        var actual = errors.Select(error =>
        {
            var attribute = syntax.FindNode(error.Location.SourceSpan) as AttributeSyntax;
            var field = attribute?.FirstAncestorOrSelf<FieldDeclarationSyntax>();
            return (error.Id, field?.Declaration.Variables.Single().Identifier.ValueText);
        });
        Assert.That(actual, Is.EqualTo(expected), FormatDiagnostics(errors));
        Assert.That(errors.All(d => d.Severity == DiagnosticSeverity.Error), Is.True);
    }

    public static void RunExercise(BindingCompilation compilation, string typeName)
    {
        var assembly = compilation.Assembly ?? throw new InvalidOperationException("The compilation did not produce an assembly.");
        var type = assembly.GetType(typeName) ?? throw new InvalidOperationException($"Exercise type '{typeName}' was not found.");
        var method = type.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)
            ?? throw new InvalidOperationException($"Exercise type '{typeName}' has no public static Run method.");
        try
        {
            var returned = method.Invoke(null, null);
            if (returned is Task<bool> result)
                returned = result.GetAwaiter().GetResult();
            else if (returned is Task task)
                task.GetAwaiter().GetResult();
            if (returned is false)
                throw new InvalidOperationException($"Exercise '{typeName}.Run' returned false.");
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
        }
    }

    public static string FormatDiagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        return string.Join(Environment.NewLine, diagnostics.Select(diagnostic => diagnostic.ToString()));
    }
}
