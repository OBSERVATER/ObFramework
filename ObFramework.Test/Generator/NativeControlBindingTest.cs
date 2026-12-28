using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ObFramework.Generator.Integrated.CDE;
using ObFramework.Plugins.UI;

namespace ObFramework.Test.Generator;

public class NativeControlBindingTest
{
    [TestCase("Godot")]
    [TestCase("UnrealSharp")]
    public void MissingBindViewIsReportedOnceForMultipleFields(string engine)
    {
        bool godot = engine == "Godot";
        string native = godot ? "Godot" : "UnrealSharp.UMG";
        string node = godot ? "Node" : "UUserWidget";
        string source = $$"""
            using ObFramework.Plugins.UI.Controls;
            namespace {{native}} { public class {{node}} { } }
            public partial class Window : {{native}}.{{node}}
            {
                [UIBindData("Title")] public object Label;
                [UIBindCommand("BuyCommand")] public object Button;
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(AUIView).Assembly.Location).Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("MissingBindView", new[] { CSharpSyntaxTree.ParseText(source) }, references);
        IIncrementalGenerator generator = godot ? new ObFramework.Generator.Godot.ViewBindingGenerator()
            : new ObFramework.Generator.UnrealSharp.ViewBindingGenerator();
        var driver = CSharpGeneratorDriver.Create(generator).RunGenerators(compilation);
        Assert.That(driver.GetRunResult().Diagnostics.Select(diagnostic => diagnostic.Id), Is.EqualTo(new[] { "OBFU106" }));
    }

    [TestCase("Godot")]
    [TestCase("UnrealSharp")]
    public void WindowReopenRefreshesStateAndSubscribesOnce(string engine)
    {
        string source = WindowSource(engine);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(AUIView).Assembly.Location).Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(Guid.NewGuid().ToString("N"),
            new[] { CSharpSyntaxTree.ParseText(source) }, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        IIncrementalGenerator generator = engine == "Godot" ? new ObFramework.Generator.Godot.ViewBindingGenerator()
            : new ObFramework.Generator.UnrealSharp.ViewBindingGenerator();
        CSharpGeneratorDriver.Create(generator, new CdeGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        Assert.That(diagnostics, Is.Empty);
        using var stream = new MemoryStream();
        var result = output.Emit(stream);
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var method = Assembly.Load(stream.ToArray()).GetType("Window")!.GetMethod("Exercise")!;
        Assert.That(method.Invoke(null, null), Is.EqualTo(true));
    }

    internal static string WindowSource(string engine)
    {
        bool godot = engine == "Godot";
        string native = godot ? "Godot" : "UnrealSharp.UMG";
        string node = godot ? "Node" : "UUserWidget";
        string label = godot ? "Label" : "UTextBlock";
        string button = godot ? "Button" : "UButton";
        string runtime = godot ? "ObFramework.Plugins.Godot.UI" : "ObFramework.Plugins.UnrealSharp.UI";
        return $$"""
            using System;
            using ObFramework.Core;
            using ObFramework.Plugins.UI;
            using ObFramework.Plugins.UI.Controls;
            using ObFramework.Integrated.ViewBinding;
            using {{native}};
            namespace {{native}}
            {
                public class {{node}} { }
                public class {{label}} { public string Value = ""; }
                public class {{button}} { public event Action Click; public void Press() => Click?.Invoke(); }
            }
            namespace {{runtime}}
            {
                public static class GeneratedUIBindingRuntime
                {
                    public static bool IsValid(object control) => control != null;
                    public static Action BindCommand({{button}} control, Action callback)
                    {
                        control.Click += callback;
                        return () => control.Click -= callback;
                    }
                    public static void SetValue({{label}} control, string text) => control.Value = text;
                    public static void SetInteractable({{button}} control, bool enabled) { }
                    public static void Send({{node}} window, AUIView view, ACommand command) => ((Shop)view).Count++;
                    public static void Report(Exception e) => throw e;
                }
            }
            public interface IShop { }
            public partial class Shop : AUIView
            {
                [ObservableProperty] private string _title;
                public int Count;
                [RelayCommand] private void Buy() => Count++;
            }
            [BindView(typeof(Shop), typeof(IShop))]
            public partial class Window : {{node}}, IShop
            {
                [UIBindData(nameof(Shop.Title))] public {{label}} Title = new();
                [UIBindCommand(nameof(Shop.BuyCommand))] public {{button}} Buy = new();
                public static bool Exercise()
                {
                    var window = new Window();
                    var view = ((IGeneratedViewBinding<Shop>)window).CreateView(null);
                    var bindings = (IGeneratedUIBinding)window;
                    bindings.Attach(view);
                    view.Title = "first";
                    bindings.RefreshBindings();
                    bindings.RefreshBindings();
                    window.Buy.Press();
                    if (window.Title.Value != "first" || view.Count != 1) return false;
                    bindings.SuspendBindings();
                    view.Title = "cached";
                    window.Buy.Press();
                    if (window.Title.Value != "first" || view.Count != 1) return false;
                    bindings.RefreshBindings();
                    window.Buy.Press();
                    bindings.Detach();
                    window.Buy.Press();
                    view.Title = "released";
                    return window.Title.Value == "cached" && view.Count == 2;
                }
            }
            """;
    }
}
