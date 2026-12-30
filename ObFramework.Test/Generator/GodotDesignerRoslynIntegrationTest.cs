using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ObFramework.Core;
using ObFramework.Generator.Integrated.CDE;
using ObFramework.Plugins.UI;

namespace ObFramework.Test.Generator;

/// <summary>
/// End-to-end Roslyn compilation and execution test for the real Godot UI Designer generator sources
/// under Packages/Godot/obframework-editor/addons/obf/Designer. Compiles the designer output with
/// C# 9 together with the real CdeGenerator and ObFramework.Generator.Godot.ViewBindingGenerator.
/// </summary>
[TestFixture]
public sealed class GodotDesignerRoslynIntegrationTest
{
    private static string? FindPackagesRoot()
    {
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "Packages", "Godot", "obframework-editor", "addons", "obf", "Designer");
            if (Directory.Exists(candidate))
                return Path.Combine(dir.FullName, "Packages");
        }
        return null;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void GeneratedPlayerFilesCompileInCSharp9AndSynchronizeTwoWayAndOneWay(bool useExistingPartial)
    {
        var packagesRoot = FindPackagesRoot();
        if (packagesRoot == null)
            Assert.Ignore("Packages submodule is not present.");

        var designerDir = Path.Combine(packagesRoot, "Godot", "obframework-editor", "addons", "obf", "Designer");
        var editorCoreDir = Path.Combine(packagesRoot, "Core", "ObFramework.Editor.Core");
        var designerSources = Directory.EnumerateFiles(designerDir, "GodotDesigner*.cs")
            .Concat(Directory.EnumerateFiles(editorCoreDir, "*.cs"))
            .Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path),
                new CSharpParseOptions(LanguageVersion.CSharp9, preprocessorSymbols: new[] { "TOOLS" }), path))
            .ToArray();

        // 1. Compile the real pure Designer assembly in memory and run Generate().
        var platformRefs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Distinct()
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList();

        var designerCompilation = CSharpCompilation.Create(
            $"Designer_{Guid.NewGuid():N}",
            designerSources,
            platformRefs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var designerStream = new MemoryStream();
        var designerEmit = designerCompilation.Emit(designerStream);
        Assert.That(designerEmit.Success, Is.True,
            "Designer core failed to compile in C# 9:\n" + string.Join(Environment.NewLine, designerEmit.Diagnostics));

        var designerAsm = Assembly.Load(designerStream.ToArray());
        var configType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerConfig")!;
        var entryType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerBindingEntry")!;
        var kindType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerBindingKind")!;
        var modeType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerBindMode")!;
        var codecType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerMetadataCodec")!;
        var generatorType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerCodeGenerator")!;
        var existingType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerExistingSources")!;

        var config = Activator.CreateInstance(configType)!;
        configType.GetProperty("Namespace")!.SetValue(config, "Game.UI");
        configType.GetProperty("ViewName")!.SetValue(config, "PlayerView");
        configType.GetProperty("WindowName")!.SetValue(config, "PlayerWindow");
        configType.GetProperty("ContractName")!.SetValue(config, "IPlayerContract");
        configType.GetProperty("ArchitectureType")!.SetValue(config, "Game.GameArchitecture");
        configType.GetProperty("Level")!.SetValue(config, "Common");
        configType.GetProperty("ScriptDirectory")!.SetValue(config, "UI/Player");

        var list = configType.GetProperty("Bindings")!.GetValue(config)!;
        var addMethod = list.GetType().GetMethod("Add")!;
        object MakeEntry(string nodePath, string controlType, string field, string kind, string member, string dataType, string mode)
        {
            var e = Activator.CreateInstance(entryType)!;
            entryType.GetProperty("NodePath")!.SetValue(e, nodePath);
            entryType.GetProperty("ControlType")!.SetValue(e, controlType);
            entryType.GetProperty("FieldName")!.SetValue(e, field);
            entryType.GetProperty("Kind")!.SetValue(e, Enum.Parse(kindType, kind));
            entryType.GetProperty("MemberName")!.SetValue(e, member);
            entryType.GetProperty("DataType")!.SetValue(e, dataType);
            entryType.GetProperty("Mode")!.SetValue(e, Enum.Parse(modeType, mode));
            return e;
        }
        addMethod.Invoke(list, new[] { MakeEntry("VBox/PlayerNameInput", "LineEdit", "_playerNameInput", "Data", "PlayerName", "string", "TwoWay") });
        addMethod.Invoke(list, new[] { MakeEntry("VBox/PlayerNameLabel", "Label", "_playerNameLabel", "Data", "PlayerName", "string", "OneWay") });
        addMethod.Invoke(list, new[] { MakeEntry("VBox/VolumeSlider", "HSlider", "_volumeSlider", "Data", "Volume", "float", "TwoWay") });
        addMethod.Invoke(list, new[] { MakeEntry("VBox/SubmitButton", "Button", "_submitButton", "Command", "SubmitCommand", "string", "OneWay") });

        // Round-trip via metadata JSON before generating.
        var json = (string)codecType.GetMethod("Serialize")!.Invoke(null, new[] { config })!;
        var tryArgs = new object?[] { json, null, null };
        Assert.That(codecType.GetMethod("TryDeserialize")!.Invoke(null, tryArgs), Is.EqualTo(true));
        var roundTripped = tryArgs[1]!;

        var existing = Activator.CreateInstance(existingType)!;
        var customViewManual = """
            #nullable enable
            using ObFramework.Plugins.UI;
            namespace Game.UI
            {
                public partial class PlayerView : AUIView
                {
                    public int SubmitCount;
                    partial void OnSubmit() => SubmitCount++;
                }
            }
            """;
        existingType.GetProperty("ViewManualSource")!.SetValue(existing, customViewManual);

        const string businessPartial = """
            using ObFramework.Plugins.UI;
            namespace Game.UI
            {
                public partial class PlayerView
                {
                    [ObservableProperty] private global::System.String m__playerName = "Original";
                    public sealed class SubmitCommand : AUICommand
                    {
                        public SubmitCommand(PlayerView view) : base(view, nameof(SubmitCommand)) { }
                        protected override void ExecuteCore() { ((PlayerView)View).SubmitCount++; }
                    }
                }
            }
            """;
        if (useExistingPartial)
        {
            customViewManual = customViewManual.Replace("partial void OnSubmit() => SubmitCount++;", "");
            existingType.GetProperty("ViewManualSource")!.SetValue(existing, customViewManual);
            existingType.GetProperty("AdditionalSources")!.SetValue(existing, new[] { businessPartial });
        }

        Dictionary<string, string> Generate(object input, string scene)
        {
            var result = generatorType.GetMethod("Generate")!.Invoke(null, new object?[] { input, scene, existing, null })!;
            var diagnostics = (System.Collections.IEnumerable)result.GetType().GetProperty("Diagnostics")!.GetValue(result)!;
            Assert.That(result.GetType().GetProperty("Success")!.GetValue(result), Is.EqualTo(true),
                string.Join(Environment.NewLine, diagnostics.Cast<object>()));
            var output = (System.Collections.IEnumerable)result.GetType().GetProperty("Files")!.GetValue(result)!;
            return output.Cast<object>().ToDictionary(
                f => (string)f.GetType().GetProperty("RelativePath")!.GetValue(f)!,
                f => (string)f.GetType().GetProperty("Content")!.GetValue(f)!);
        }

        var files = Generate(roundTripped, "res://UI/Player/PlayerWindow.tscn");
        Assert.That(files.Keys, Is.EquivalentTo(new[]
        {
            "UI/Player/PlayerView.cs",
            "UI/Player/PlayerView.g.cs",
            "UI/Player/PlayerWindow.cs",
            "UI/Player/PlayerWindow.g.cs",
        }));
        Assert.That(files["UI/Player/PlayerView.cs"], Is.EqualTo(customViewManual));
        Assert.That(files["UI/Player/PlayerView.g.cs"], Does.Not.Contain("Godot"));
        Assert.That(Regex.Matches(files["UI/Player/PlayerView.g.cs"], @"private string _playerName\b").Count,
            Is.EqualTo(useExistingPartial ? 0 : 1));
        if (useExistingPartial) files["Business/Commands.cs"] = businessPartial;

        // A second saved scene initially shares all members. Removing its slider and button
        // must leave the first window operational and keep the same business declarations.
        var shared = files["UI/Player/PlayerView.g.cs"];
        existingType.GetProperty("ViewGeneratedSource")!.SetValue(existing, shared);
        configType.GetProperty("WindowName")!.SetValue(config, "SummaryWindow");
        const string summaryPath = "res://UI/Player/SummaryWindow.tscn";
        var summary = Generate(config, summaryPath);
        existingType.GetProperty("WindowManualSource")!.SetValue(existing, summary["UI/Player/SummaryWindow.cs"]);
        existingType.GetProperty("WindowGeneratedSource")!.SetValue(existing, summary["UI/Player/SummaryWindow.g.cs"]);
        ((System.Collections.IList)list).Clear();
        addMethod.Invoke(list, new[] { MakeEntry("Heading", "Label", "_heading", "Data", "PlayerName", "string", "OneWay") });
        summary = Generate(config, summaryPath);
        Assert.That(summary["UI/Player/PlayerView.g.cs"], Is.EqualTo(shared));
        files["UI/Player/SummaryWindow.cs"] = summary["UI/Player/SummaryWindow.cs"];
        files["UI/Player/SummaryWindow.g.cs"] = summary["UI/Player/SummaryWindow.g.cs"];

        // 2. Compile generated files + minimal Godot stubs in C# 9 using real CdeGenerator & Godot ViewBindingGenerator.
        const string godotStub = """
            using System;
            using System.Collections.Generic;
            using ObFramework.Core;
            using ObFramework.Plugins.UI;

            namespace Godot
            {
                [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
                public sealed class ExportAttribute : Attribute { }
                public class GodotObject { }
                public class Node : GodotObject
                {
                    public readonly Dictionary<string, Node> Children = new();
                    public T GetNodeOrNull<T>(string path) where T : Node =>
                        Children.TryGetValue(path, out var node) ? node as T : null;
                    public virtual void _Ready() { }
                }
                public class Control : Node { }
                public class Label : Control { public string Text = ""; }
                public class LineEdit : Control
                {
                    private string _text = "";
                    public event Action<string> TextChanged;
                    public string Text { get => _text; set { if (_text == value) return; _text = value; } }
                    public void SimulateUserInput(string value) { _text = value; TextChanged?.Invoke(value); }
                }
                public class Range : Control
                {
                    private double _value;
                    public event Action<double> ValueChanged;
                    public double Value { get => _value; set => _value = value; }
                    public void SetValueNoSignal(double value) => _value = value;
                    public void SimulateUserDrag(double value) { _value = value; ValueChanged?.Invoke(value); }
                }
                public class Slider : Range { }
                public class HSlider : Slider { }
                public class BaseButton : Control { public bool Disabled; }
                public class Button : BaseButton
                {
                    public event Action Pressed;
                    public void Press() => Pressed?.Invoke();
                }
            }
            namespace ObFramework.Plugins.Godot.UI
            {
                public abstract partial class AUIWindow : global::Godot.Control, IUIWindow
                {
                    public abstract IArchitecture GetArchitecture();
                    public abstract EUILevel Level { get; }
                }
                public static class GeneratedUIBindingRuntime
                {
                    public static bool IsValid(global::Godot.GodotObject control) => control != null;
                    public static Action BindChange(global::Godot.LineEdit control, Action<string> callback)
                    {
                        control.TextChanged += callback;
                        return () => control.TextChanged -= callback;
                    }
                    public static Action BindChange(global::Godot.Slider control, Action<float> callback)
                    {
                        Action<double> handler = v => callback((float)v);
                        control.ValueChanged += handler;
                        return () => control.ValueChanged -= handler;
                    }
                    public static Action BindCommand(global::Godot.Button control, Action callback)
                    {
                        control.Pressed += callback;
                        return () => control.Pressed -= callback;
                    }
                    public static void SetValue(global::Godot.Label control, string value) { if (control.Text != value) control.Text = value; }
                    public static void SetValue(global::Godot.LineEdit control, string value) { if (control.Text != value) control.Text = value; }
                    public static void SetValue(global::Godot.Slider control, float value) => control.SetValueNoSignal(value);
                    public static float GetValue(global::Godot.Slider control) => (float)control.Value;
                    public static void SetInteractable(global::Godot.BaseButton control, bool value) => control.Disabled = !value;
                    public static void Send(global::Godot.Node context, AUIView view, ACommand command) =>
                        UIBindingDispatch.Send(view, command, Report);
                    public static void Report(Exception error) => throw error;
                }
            }
            namespace Game
            {
                public sealed class GameArchitecture : AArchitecture<GameArchitecture>
                {
                    protected override void Init() { }
                }
            }
            public static class Harness
            {
                public static void Verify()
                {
                    var window = new Game.UI.PlayerWindow();
                    var input = new Godot.LineEdit();
                    var label = new Godot.Label();
                    var slider = new Godot.HSlider();
                    var button = new Godot.Button();
                    window.Children["VBox/PlayerNameInput"] = input;
                    window.Children["VBox/PlayerNameLabel"] = label;
                    window.Children["VBox/VolumeSlider"] = slider;
                    window.Children["VBox/SubmitButton"] = button;
                    window._Ready();

                    var view = ((ObFramework.Core.ViewBinding.IGeneratedViewBinding<Game.UI.PlayerView>)window).CreateView(Game.GameArchitecture.Interface);
                    ((ObFramework.Core.ICanSetArchitecture)view).SetArchitecture(Game.GameArchitecture.Interface);
                    var bindings = (ObFramework.Plugins.UI.Controls.IGeneratedUIBinding)window;
                    bindings.Attach(view);
                    bindings.RefreshBindings();

                    var summary = new Game.UI.SummaryWindow();
                    var heading = new Godot.Label();
                    summary.Children["Heading"] = heading;
                    summary._Ready();
                    var summaryBindings = (ObFramework.Plugins.UI.Controls.IGeneratedUIBinding)summary;
                    summaryBindings.Attach(view);
                    summaryBindings.RefreshBindings();

                    // Input -> View -> both native windows
                    input.SimulateUserInput("Alice");
                    if (view.PlayerName != "Alice" || label.Text != "Alice" || heading.Text != "Alice")
                        throw new Exception($"TwoWay input failed: view={view.PlayerName}, label={label.Text}");

                    summaryBindings.Detach();
                    // View -> Input & Label
                    view.PlayerName = "Bob";
                    if (input.Text != "Bob" || label.Text != "Bob" || heading.Text != "Alice")
                        throw new Exception($"View update failed: input={input.Text}, label={label.Text}");

                    // Slider TwoWay
                    slider.SimulateUserDrag(0.75);
                    if (Math.Abs(view.Volume - 0.75f) > 0.0001f)
                        throw new Exception($"Slider -> View failed: {view.Volume}");
                    view.Volume = 0.25f;
                    if (Math.Abs(slider.Value - 0.25) > 0.0001)
                        throw new Exception($"View -> Slider failed: {slider.Value}");

                    // Button command
                    button.Press();
                    if (view.SubmitCount != 1)
                        throw new Exception($"Button command failed: {view.SubmitCount}");

                    // Suspend -> ignored; Refresh -> resyncs latest state
                    bindings.SuspendBindings();
                    input.SimulateUserInput("Ignored");
                    view.PlayerName = "Resumed";
                    button.Press();
                    if (label.Text != "Bob" || view.SubmitCount != 1)
                        throw new Exception($"Suspend failed: label={label.Text}, count={view.SubmitCount}");
                    bindings.RefreshBindings();
                    if (input.Text != "Resumed" || label.Text != "Resumed")
                        throw new Exception($"Refresh failed: input={input.Text}, label={label.Text}");

                    // Detach -> no stale updates
                    bindings.Detach();
                    view.PlayerName = "Detached";
                    button.Press();
                    if (label.Text != "Resumed" || view.SubmitCount != 1)
                        throw new Exception($"Detach failed: label={label.Text}, count={view.SubmitCount}");
                }
            }
            """;

        var parseOptions = new CSharpParseOptions(LanguageVersion.CSharp9);
        var trees = files.Values.Select(text => CSharpSyntaxTree.ParseText(text, parseOptions))
            .Append(CSharpSyntaxTree.ParseText(godotStub, parseOptions))
            .ToArray();
        var gameRefs = platformRefs
            .Append(MetadataReference.CreateFromFile(typeof(IArchitecture).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(AUIView).Assembly.Location))
            .ToList();

        var compilation = CSharpCompilation.Create(
            $"GodotDesignerGame_{Guid.NewGuid():N}",
            trees,
            gameRefs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        CSharpGeneratorDriver.Create(
                new ISourceGenerator[]
                {
                    new CdeGenerator().AsSourceGenerator(),
                    new ObFramework.Generator.Godot.ViewBindingGenerator().AsSourceGenerator(),
                },
                parseOptions: parseOptions)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generatorDiagnostics);

        Assert.That(generatorDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty,
            string.Join(Environment.NewLine, generatorDiagnostics));

        using var stream = new MemoryStream();
        var emit = output.Emit(stream);
        Assert.That(emit.Success, Is.True, string.Join(Environment.NewLine, emit.Diagnostics));

        var gameAsm = Assembly.Load(stream.ToArray());
        gameAsm.GetType("Harness")!.GetMethod("Verify")!.Invoke(null, null);
    }
}
