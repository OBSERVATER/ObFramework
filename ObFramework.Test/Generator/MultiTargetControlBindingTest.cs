using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ObFramework.Core;
using ObFramework.Generator.Integrated.CDE;
using ObFramework.Plugins.UI;

namespace ObFramework.Test.Generator;

/// <summary>
/// End-to-end C# 9 compilation, runtime behavior, and diagnostic tests for binding multiple native
/// targets on the same control and binding third-party writable control properties across Unity,
/// Godot, and UnrealSharp.
/// </summary>
[TestFixture]
public sealed class MultiTargetControlBindingTest
{
    [Test]
    public void UnitySupportsMultipleTargetsCustomControlsBindableSourcesAndIndependentRefresh()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Reflection;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Adapter.Unity.ViewBinding;
            using ObFramework.Plugins.UI;
            using ObFramework.Plugins.Unity.UI;
            using UnityEngine;

            namespace MultiTargetUnitySample
            {
                public struct UiColor : IEquatable<UiColor>
                {
                    public readonly byte R, G, B;
                    public UiColor(byte r, byte g, byte b) { R = r; G = g; B = b; }
                    public bool Equals(UiColor other) => R == other.R && G == other.G && B == other.B;
                    public override bool Equals(object obj) => obj is UiColor other && Equals(other);
                    public override int GetHashCode() => (R << 16) | (G << 8) | B;
                }

                public class StyledText : UnityEngine.UI.Text
                {
                    private string _caption;
                    private UiColor _color = new UiColor(99, 99, 99);
                    private bool _visible;
                    public int TextWrites;
                    public int ColorWrites;
                    public int VisibleWrites;

                    public new string text
                    {
                        get => _caption;
                        set { TextWrites++; _caption = value; }
                    }
                    public UiColor color
                    {
                        get => _color;
                        set { ColorWrites++; _color = value; }
                    }
                    public bool Visible
                    {
                        get => _visible;
                        set { VisibleWrites++; _visible = value; }
                    }
                }

                public class StyledInputField : UnityEngine.UI.InputField
                {
                    private UiColor _tint;
                    public int TintWrites;
                    public UiColor Tint
                    {
                        get => _tint;
                        set { TintWrites++; _tint = value; }
                    }
                }

                public class StyledButton : UnityEngine.UI.Button
                {
                    private UiColor _tint;
                    public int TintWrites;
                    public UiColor Tint
                    {
                        get => _tint;
                        set { TintWrites++; _tint = value; }
                    }
                }

                public class CustomGaugeBase : MonoBehaviour
                {
                    private float _progress;
                    public int ProgressWrites;
                    public float Progress
                    {
                        get => _progress;
                        set { ProgressWrites++; _progress = value; }
                    }
                }

                public sealed class CustomGauge : CustomGaugeBase
                {
                    private string _label;
                    private UiColor _color = new UiColor(99, 99, 99);
                    private bool _interactable;
                    public int LabelWrites;
                    public int ColorWrites;
                    public int InteractableWrites;
                    public int WriteOnlyWrites;
                    public string LastWriteOnly;

                    public string Label { get => _label; set { LabelWrites++; _label = value; } }
                    public UiColor Color { get => _color; set { ColorWrites++; _color = value; } }
                    public bool Interactable { get => _interactable; set { InteractableWrites++; _interactable = value; } }
                    public string WriteOnlyCaption { set { WriteOnlyWrites++; LastWriteOnly = value; } }
                }

                public sealed class PlainWidget
                {
                    private string _header;
                    public int HeaderWrites;
                    public string Header { get => _header; set { HeaderWrites++; _header = value; } }
                }

                public struct ValueWidget
                {
                    public int Count { get; set; }
                }

                public interface IMultiView { }

                public sealed class MultiArchitecture : AArchitecture<MultiArchitecture>
                {
                    protected override void Init() { }
                }

                public partial class MultiView : AUIView
                {
                    [ObservableProperty] private string _title = "Hello";
                    [ObservableProperty] private UiColor _titleColor = new UiColor(255, 0, 0);
                    [ObservableProperty] private bool _isVisible = true;
                    [ObservableProperty] private int _level = 3;
                    [ObservableProperty] private string _draft = "Init";
                    [ObservableProperty]
                    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
                    private bool _canSubmit = true;
                    [ObservableProperty] private bool _sharedFlag = true;
                    [ObservableProperty] private IBindableProperty<UiColor> _dynamicTint;
                    public BindableProperty<string> BindableCaption { get; } = new BindableProperty<string>("B0");
                    public int SubmitCount;

                    public void RaisePropertyChanged(string name) => NotifyPropertyChanged(name);

                    public bool CanSubmitNow() => CanSubmit;

                    [RelayCommand(CanExecute = nameof(CanSubmitNow))]
                    private void Submit() => SubmitCount++;
                }

                [BindView(typeof(MultiView), typeof(IMultiView))]
                public partial class MultiController : MonoBehaviour, IMultiView
                {
                    // Same control: default/explicit text + color + visible.
                    [UIBindData(nameof(MultiView.Title), Target = "text")]
                    [UIBindData(nameof(MultiView.TitleColor), Target = "color")]
                    [UIBindData(nameof(MultiView.IsVisible), Target = "Visible")]
                    public StyledText HeaderText;

                    // Legacy default binding remains compatible (int -> Text.text without Format).
                    [UIBindData(nameof(MultiView.Level))]
                    public UnityEngine.UI.Text LegacyLevelText;

                    // Same input control: explicit default target TwoWay + separate OneWay target.
                    [UIBindData(nameof(MultiView.Draft), Target = "text", Mode = UIBindMode.TwoWay)]
                    [UIBindData(nameof(MultiView.TitleColor), Target = "Tint")]
                    public StyledInputField DraftInput;

                    // Button with explicit non-interactable target alongside [UIBindCommand].
                    [UIBindData(nameof(MultiView.TitleColor), Target = "Tint")]
                    [UIBindCommand(nameof(MultiView.SubmitCommand))]
                    public StyledButton SubmitButton;

                    // Standalone Button with explicit interactable target (no command).
                    [UIBindData(nameof(MultiView.CanSubmit), Target = "interactable")]
                    public UnityEngine.UI.Button ManualButton;

                    // Third-party MonoBehaviour control with inherited property, Format, write-only, and BindableProperty.
                    [UIBindData(nameof(MultiView.BindableCaption), Target = "Label")]
                    [UIBindData(nameof(MultiView.DynamicTint), Target = "Color")]
                    [UIBindData(nameof(MultiView.Level), Target = "Progress")]
                    [UIBindData(nameof(MultiView.SharedFlag), Target = "Interactable")]
                    [UIBindData(nameof(MultiView.Level), Target = "WriteOnlyCaption", Format = "Lv.{0}")]
                    public CustomGauge Gauge;

                    // Non-UnityEngine.Object plain C# control.
                    [UIBindData(nameof(MultiView.Title), Target = "Header")]
                    public PlainWidget Plain;

                    // Non-readonly value type field.
                    [UIBindData(nameof(MultiView.Level), Target = "Count")]
                    public ValueWidget ValueBox;
                }

                public static class Exercise
                {
                    private static void Require(bool condition, string message)
                    {
                        if (!condition) throw new InvalidOperationException(message);
                    }

                    public static void Run()
                    {
                        var architecture = MultiArchitecture.Interface;
                        try
                        {
                            var tint1 = new BindableProperty<UiColor>(new UiColor(1, 2, 3));
                            var tint2 = new BindableProperty<UiColor>(new UiColor(4, 5, 6));
                            var controller = new MultiController
                            {
                                HeaderText = new StyledText(),
                                LegacyLevelText = new UnityEngine.UI.Text(),
                                DraftInput = new StyledInputField(),
                                SubmitButton = new StyledButton(),
                                ManualButton = new UnityEngine.UI.Button(),
                                Gauge = new CustomGauge(),
                                Plain = new PlainWidget(),
                            };

                            var view = (MultiView)((IGeneratedViewBinding<IController>)controller).CreateView(architecture);
                            ((ICanSetArchitecture)view).SetArchitecture(architecture);

                            // Initial refresh
                            Require(controller.HeaderText.text == "Hello", "initial explicit text");
                            Require(controller.HeaderText.color.Equals(new UiColor(255, 0, 0)), "initial color");
                            Require(controller.HeaderText.Visible, "initial visible");
                            Require(controller.HeaderText.TextWrites == 1 && controller.HeaderText.ColorWrites == 1 && controller.HeaderText.VisibleWrites == 1, "initial single write per target");
                            Require(controller.LegacyLevelText.text == "3", "legacy default int->text without Format preserved");
                            Require(controller.DraftInput.text == "Init" && controller.DraftInput.Tint.Equals(new UiColor(255, 0, 0)), "input initial values");
                            Require(controller.SubmitButton.interactable && controller.SubmitButton.Tint.Equals(new UiColor(255, 0, 0)), "button command + color target");
                            Require(controller.ManualButton.interactable, "standalone button interactable binding");
                            Require(controller.Gauge.Label == "B0" && controller.Gauge.Color.Equals(default(UiColor)), "bindable + null bindable initial");
                            Require(Math.Abs(controller.Gauge.Progress - 3f) < 0.0001f, "implicit int->float widening");
                            Require(controller.Gauge.Interactable, "custom interactable");
                            Require(controller.Gauge.LastWriteOnly == "Lv.3" && controller.Gauge.WriteOnlyWrites == 1, "write-only target with Format");
                            Require(controller.Plain.Header == "Hello", "plain non-UnityEngine.Object control bound");
                            Require(controller.ValueBox.Count == 3, "struct control field updated");

                            // Independent target refresh: updating Title touches text only.
                            view.Title = "World";
                            Require(controller.HeaderText.TextWrites == 2, "text updated");
                            Require(controller.HeaderText.ColorWrites == 1, "color untouched when Title changed");
                            Require(controller.HeaderText.VisibleWrites == 1, "visible untouched when Title changed");
                            Require(controller.Plain.Header == "World" && controller.Plain.HeaderWrites == 2, "plain control refreshed");

                            // Updating TitleColor touches color/tint only.
                            var green = new UiColor(0, 255, 0);
                            view.TitleColor = green;
                            Require(controller.HeaderText.TextWrites == 2, "text untouched when TitleColor changed");
                            Require(controller.HeaderText.ColorWrites == 2 && controller.HeaderText.color.Equals(green), "color updated");
                            Require(controller.HeaderText.VisibleWrites == 1, "visible untouched when TitleColor changed");
                            Require(controller.DraftInput.TintWrites == 2 && controller.SubmitButton.TintWrites == 2, "sibling tint targets updated");

                            // Updating IsVisible touches Visible only.
                            view.IsVisible = false;
                            Require(controller.HeaderText.TextWrites == 2 && controller.HeaderText.ColorWrites == 2 && controller.HeaderText.VisibleWrites == 2, "only Visible updated");

                            // Equal assignment does not invoke native setter again.
                            view.RaisePropertyChanged(nameof(MultiView.TitleColor));
                            Require(controller.HeaderText.ColorWrites == 2, "equal struct value skipped redundant write");

                            // TwoWay explicit Target = "text" on InputField
                            controller.DraftInput.text = "Edited";
                            Require(view.Draft == "Edited", "TwoWay explicit text wrote back");
                            Require(controller.DraftInput.TintWrites == 2, "TwoWay edit did not touch Tint");
                            view.Draft = "FromView";
                            Require(controller.DraftInput.text == "FromView", "View update reflected in InputField");

                            // Command + explicit Tint target on the same Button
                            controller.SubmitButton.onClick.Invoke();
                            Require(view.SubmitCount == 1, "command dispatched on same Button field");
                            view.CanSubmit = false;
                            Require(!controller.SubmitButton.interactable && !controller.ManualButton.interactable, "interactable updated via both command and explicit binding");
                            Require(controller.SubmitButton.TintWrites == 2, "CanExecute change did not touch Tint");

                            // BindableProperty swap + null + release
                            view.BindableCaption.Value = "B1";
                            Require(controller.Gauge.Label == "B1" && controller.Gauge.LabelWrites == 2, "bindable push updated custom Label");
                            Require(controller.Gauge.ColorWrites == 1, "bindable push did not touch Color");

                            view.DynamicTint = tint1;
                            Require(controller.Gauge.Color.Equals(new UiColor(1, 2, 3)), "dynamic bindable attached");
                            view.DynamicTint = tint2;
                            Require(controller.Gauge.Color.Equals(new UiColor(4, 5, 6)), "dynamic bindable swapped");
                            tint1.Value = new UiColor(9, 9, 9);
                            Require(controller.Gauge.Color.Equals(new UiColor(4, 5, 6)), "old bindable ignored");

                            // Disable / Enable / Destroy releases every bindable source
                            var disable = typeof(MultiController).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic)!;
                            var enable = typeof(MultiController).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic)!;
                            var destroy = typeof(MultiController).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;
                            disable.Invoke(controller, null);
                            view.BindableCaption.Value = "B2";
                            Require(controller.Gauge.Label == "B1", "disabled control ignored update");
                            enable.Invoke(controller, null);
                            Require(controller.Gauge.Label == "B2", "enable resynced and resubscribed");
                            destroy.Invoke(controller, null);
                            view.BindableCaption.Value = "B3";
                            Require(controller.Gauge.Label == "B2", "destroyed control ignored update");
                            Require(GeneratedUIBindingRuntime.Errors.Count == 0, "no runtime errors");
                        }
                        finally
                        {
                            architecture.Deinit();
                        }
                    }
                }
            }
            """;

        var compilation = UnityBindingTestHarness.Compile(source);
        Assert.That(UnityBindingTestHarness.FormatDiagnostics(compilation.GeneratorDiagnostics), Is.Empty);
        UnityBindingTestHarness.RunExercise(compilation, "MultiTargetUnitySample.Exercise");
    }

    [TestCase("Godot")]
    [TestCase("UnrealSharp")]
    public void PortableEnginesSupportMultipleTargetsCustomControlsAndIndependentRefresh(string engine)
    {
        bool godot = engine == "Godot";
        string native = godot ? "Godot" : "UnrealSharp.UMG";
        string root = godot ? "GodotObject" : "UObject";
        string rootNs = godot ? "Godot" : "UnrealSharp.CoreUObject";
        string node = godot ? "Node" : "UUserWidget";
        string baseWidget = godot ? "CanvasItem" : "UWidget";
        string label = godot ? "Label" : "UTextBlock";
        string input = godot ? "LineEdit" : "UEditableTextBox";
        string button = godot ? "Button" : "UButton";
        string slider = godot ? "Slider" : "USlider";
        string colorProp = godot ? "Modulate" : "ColorAndOpacity";
        string visibleProp = godot ? "Visible" : "IsEnabled";
        string runtime = godot ? "ObFramework.Plugins.Godot.UI" : "ObFramework.Plugins.UnrealSharp.UI";

        string usingRoot = godot ? "" : $"using {rootNs};";
        string source = $$"""
            using System;
            using System.Collections.Generic;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Plugins.UI;
            using ObFramework.Plugins.UI.Controls;
            {{usingRoot}}
            using {{native}};

            namespace {{rootNs}}
            {
                public class {{root}} { public bool IsAlive = true; }
            }

            namespace {{native}}
            {
                public struct EngineColor : IEquatable<EngineColor>
                {
                    public readonly int Value;
                    public EngineColor(int value) => Value = value;
                    public bool Equals(EngineColor other) => Value == other.Value;
                    public override bool Equals(object obj) => obj is EngineColor other && Equals(other);
                    public override int GetHashCode() => Value;
                }

                public class {{node}} : {{root}} { }

                public class {{baseWidget}} : {{node}}
                {
                    private EngineColor _color;
                    private bool _flag;
                    public int ColorWrites;
                    public int FlagWrites;

                    public EngineColor {{colorProp}} { get => _color; set { ColorWrites++; _color = value; } }
                    public bool {{visibleProp}} { get => _flag; set { FlagWrites++; _flag = value; } }
                }

                public class {{label}} : {{baseWidget}}
                {
                    public string Text = "";
                    public int TextWrites;
                }

                public class {{input}} : {{baseWidget}}
                {
                    private string _text = "";
                    public int TextWrites;
                    public event Action<string> TextChanged;
                    public string Text
                    {
                        get => _text;
                        set { TextWrites++; _text = value; TextChanged?.Invoke(value); }
                    }
                    public void SimulateInput(string value) { _text = value; TextChanged?.Invoke(value); }
                }

                public class {{slider}} : {{baseWidget}}
                {
                    private double _value;
                    public int ValueWrites;
                    public event Action<float> ValueChanged;
                    public double Value
                    {
                        get => _value;
                        set { ValueWrites++; _value = value; ValueChanged?.Invoke((float)value); }
                    }
                    public void SimulateDrag(float value) { _value = value; ValueChanged?.Invoke(value); }
                }

                public class {{button}} : {{baseWidget}}
                {
                    public bool Interactable = true;
                    public event Action Clicked;
                    public void Press() => Clicked?.Invoke();
                }

                public sealed class CustomBadge : {{baseWidget}}
                {
                    private string _caption;
                    public int CaptionWrites;
                    public string Caption { get => _caption; set { CaptionWrites++; _caption = value; } }
                }
            }

            namespace {{runtime}}
            {
                public static class GeneratedUIBindingRuntime
                {
                    public static bool IsValid({{root}} control) => control != null && control.IsAlive;
                    public static Action BindChange({{input}} control, Action<string> callback)
                    {
                        control.TextChanged += callback;
                        return () => control.TextChanged -= callback;
                    }
                    public static Action BindChange({{slider}} control, Action<float> callback)
                    {
                        control.ValueChanged += callback;
                        return () => control.ValueChanged -= callback;
                    }
                    public static Action BindCommand({{button}} control, Action callback)
                    {
                        control.Clicked += callback;
                        return () => control.Clicked -= callback;
                    }
                    public static void SetValue({{label}} control, string value)
                    {
                        if (control.Text != value) { control.TextWrites++; control.Text = value; }
                    }
                    public static void SetValue({{input}} control, string value)
                    {
                        if (control.Text != value) control.Text = value;
                    }
                    public static void SetValue({{slider}} control, float value)
                    {
                        if (Math.Abs(control.Value - value) > 0.0001) control.Value = value;
                    }
                    public static float GetValue({{slider}} control) => (float)control.Value;
                    public static void SetInteractable({{button}} control, bool value) => control.Interactable = value;
                    public static void Send({{node}} window, AUIView view, ACommand command) =>
                        UIBindingDispatch.Send(view, command, Report);
                    public static void Report(Exception error) => throw error;
                }
            }

            namespace MultiTargetPortableSample
            {
                public sealed class PlainStatusBox
                {
                    private string _status;
                    public int StatusWrites;
                    public string Status { get => _status; set { StatusWrites++; _status = value; } }
                }

                public interface IPortableMultiView { }

                public sealed class PortableArchitecture : AArchitecture<PortableArchitecture>
                {
                    protected override void Init() { }
                }

                public partial class PortableView : AUIView
                {
                    [ObservableProperty] private string _title = "Hello";
                    [ObservableProperty] private EngineColor _tint = new EngineColor(10);
                    [ObservableProperty] private bool _flag = true;
                    [ObservableProperty] private string _draft = "D0";
                    [ObservableProperty] private float _volume = 0.25f;
                    [ObservableProperty] private int _score = 7;
                    public BindableProperty<string> DynamicCaption { get; } = new BindableProperty<string>("C0");
                    public int ClickCount;

                    [RelayCommand]
                    private void Submit() => ClickCount++;
                }

                [BindView(typeof(PortableView), typeof(IPortableMultiView))]
                public partial class PortableWindow : {{node}}, IPortableMultiView
                {
                    [UIBindData(nameof(PortableView.Title))]
                    [UIBindData(nameof(PortableView.Tint), Target = "{{colorProp}}")]
                    [UIBindData(nameof(PortableView.Flag), Target = "{{visibleProp}}")]
                    public {{label}} TitleLabel = new();

                    [UIBindData(nameof(PortableView.Draft), Target = "Text", Mode = UIBindMode.TwoWay)]
                    [UIBindData(nameof(PortableView.Tint), Target = "{{colorProp}}")]
                    public {{input}} DraftInput = new();

                    [UIBindData(nameof(PortableView.Volume), Target = "Value", Mode = UIBindMode.TwoWay)]
                    public {{slider}} VolumeSlider = new();

                    [UIBindData(nameof(PortableView.Tint), Target = "{{colorProp}}")]
                    [UIBindCommand(nameof(PortableView.SubmitCommand))]
                    public {{button}} SubmitButton = new();

                    [UIBindData(nameof(PortableView.DynamicCaption), Target = "Caption")]
                    public CustomBadge Badge = new();

                    [UIBindData(nameof(PortableView.Score), Target = "Caption", Format = "Score: {0}")]
                    public CustomBadge ScoreBadge = new();

                    [UIBindData(nameof(PortableView.Title), Target = "Status")]
                    public PlainStatusBox Plain = new();
                }
            }
            """;

        const string exercise = """
            namespace MultiTargetPortableSample
            {
                public static class Exercise
                {
                    private static void Require(bool condition, string message)
                    {
                        if (!condition) throw new InvalidOperationException(message);
                    }

                    public static void Run()
                    {
                        var architecture = PortableArchitecture.Interface;
                        try
                        {
                            var window = new PortableWindow();
                            var view = (PortableView)((IGeneratedViewBinding<IController>)window).CreateView(architecture);
                            ((ICanSetArchitecture)view).SetArchitecture(architecture);
                            var bindings = (IGeneratedUIBinding)window;
                            bindings.Attach(view);
                            bindings.RefreshBindings();

                            Require(window.TitleLabel.Text == "Hello" && window.TitleLabel.TextWrites == 1, "default text initial");
                            Require(window.TitleLabel.{{colorProp}}.Value == 10 && window.TitleLabel.ColorWrites == 1, "explicit color initial");
                            Require(window.TitleLabel.{{visibleProp}} && window.TitleLabel.FlagWrites == 1, "explicit flag initial");
                            Require(window.Badge.Caption == "C0" && window.ScoreBadge.Caption == "Score: 7", "custom badge + formatted target");
                            Require(window.Plain.Status == "Hello", "plain non-native control updated");
                            Require(window.SubmitButton.{{colorProp}}.Value == 10, "button explicit target alongside command");

                            // Independent refresh on same Label
                            view.Title = "World";
                            Require(window.TitleLabel.TextWrites == 2 && window.TitleLabel.ColorWrites == 1 && window.TitleLabel.FlagWrites == 1, "Title only writes Text");
                            view.Tint = new EngineColor(22);
                            Require(window.TitleLabel.TextWrites == 2 && window.TitleLabel.ColorWrites == 2 && window.TitleLabel.FlagWrites == 1, "Tint only writes color");
                            view.Flag = false;
                            Require(window.TitleLabel.TextWrites == 2 && window.TitleLabel.ColorWrites == 2 && window.TitleLabel.FlagWrites == 2, "Flag only writes flag");

                            // TwoWay explicit Text & float->double Slider without feedback loop
                            window.DraftInput.SimulateInput("Edited");
                            Require(view.Draft == "Edited" && window.DraftInput.ColorWrites == 2, "explicit TwoWay input writes back independently");
                            view.Draft = "Synced";
                            Require(window.DraftInput.Text == "Synced", "View update pushes to explicit Text");

                            window.VolumeSlider.SimulateDrag(0.75f);
                            Require(Math.Abs(view.Volume - 0.75f) < 0.0001f, "explicit Slider TwoWay writes back float");
                            view.Volume = 0.5f;
                            Require(Math.Abs(window.VolumeSlider.Value - 0.5) < 0.0001, "View float widens cleanly to double Slider.Value");

                            // Command on same Button
                            window.SubmitButton.Press();
                            Require(view.ClickCount == 1, "command dispatched on Button with explicit target");

                            // Bindable update + Suspend + Detach
                            view.DynamicCaption.Value = "C1";
                            Require(window.Badge.Caption == "C1" && window.Badge.CaptionWrites == 2, "bindable push updates custom control");
                            bindings.SuspendBindings();
                            view.DynamicCaption.Value = "C2";
                            Require(window.Badge.Caption == "C1", "suspended target ignores update");
                            bindings.RefreshBindings();
                            Require(window.Badge.Caption == "C2", "resume resyncs");
                            bindings.Detach();
                            view.DynamicCaption.Value = "C3";
                            Require(window.Badge.Caption == "C2", "detached target ignores update");
                        }
                        finally
                        {
                            architecture.Deinit();
                        }
                    }
                }
            }
            """;

        var fullSource = source + Environment.NewLine + exercise.Replace("{{colorProp}}", colorProp).Replace("{{visibleProp}}", visibleProp);
        var (assembly, diagnostics) = CompilePortable(engine, fullSource);
        Assert.That(diagnostics, Is.Empty, string.Join(Environment.NewLine, diagnostics));
        InvokeRun(assembly, "MultiTargetPortableSample.Exercise");
    }

    [TestCase("DuplicateDefaultAndExplicit", """
        [UIBindData(nameof(TestView.Title))]
        [UIBindData(nameof(TestView.OtherTitle), Target = "text")]
        public UnityEngine.UI.Text Header;
        """, "OBFU105", "Header", "text", 2)]
    [TestCase("DuplicateExplicitAndExplicit", """
        [UIBindData(nameof(TestView.Color), Target = "color")]
        [UIBindData(nameof(TestView.OtherColor), Target = "color")]
        public CustomControl Widget;
        """, "OBFU105", "Widget", "color", 2)]
    [TestCase("ExplicitInteractableConflictsWithCommand", """
        [UIBindData(nameof(TestView.Flag), Target = "interactable")]
        [UIBindCommand(nameof(TestView.SubmitCommand))]
        public UnityEngine.UI.Button SubmitBtn;
        """, "OBFU105", "SubmitBtn", "interactable", 1)]
    [TestCase("DuplicateTwoWayDifferentFieldsDefaultAndExplicit", """
        [UIBindData(nameof(TestView.Title), Mode = UIBindMode.TwoWay)]
        public UnityEngine.UI.InputField First;
        [UIBindData(nameof(TestView.Title), Target = "text", Mode = UIBindMode.TwoWay)]
        public UnityEngine.UI.InputField Second;
        """, "OBFU105", "Second", "TestView.Title", 3)]
    [TestCase("ReadOnlyProperty", """
        [UIBindData(nameof(TestView.Title), Target = "ReadOnlyProp")]
        public CustomControl Widget;
        """, "OBFU108", "Widget", "ReadOnlyProp", 1)]
    [TestCase("PrivateSetterProperty", """
        [UIBindData(nameof(TestView.Title), Target = "PrivateSetProp")]
        public CustomControl Widget;
        """, "OBFU108", "Widget", "PrivateSetProp", 1)]
    [TestCase("InitOnlyProperty", """
        [UIBindData(nameof(TestView.Count), Target = "InitOnlyProp")]
        public CustomControl Widget;
        """, "OBFU108", "Widget", "InitOnlyProp", 1)]
    [TestCase("ReadOnlyField", """
        [UIBindData(nameof(TestView.Title), Target = "ReadOnlyField")]
        public CustomControl Widget;
        """, "OBFU108", "Widget", "ReadOnlyField", 1)]
    [TestCase("StaticProperty", """
        [UIBindData(nameof(TestView.Title), Target = "StaticProp")]
        public CustomControl Widget;
        """, "OBFU108", "Widget", "StaticProp", 1)]
    [TestCase("MissingTargetProperty", """
        [UIBindData(nameof(TestView.Title), Target = "NoSuchProp")]
        public CustomControl Widget;
        """, "OBFU108", "Widget", "NoSuchProp", 1)]
    [TestCase("MethodTargetRejected", """
        [UIBindData(nameof(TestView.Title), Target = "SetTitle")]
        public CustomControl Widget;
        """, "OBFU108", "Widget", "SetTitle", 1)]
    [TestCase("DerivedReadOnlyHidesBaseWritable", """
        [UIBindData(nameof(TestView.Title), Target = "Shadowed")]
        public DerivedControl Widget;
        """, "OBFU108", "Widget", "Shadowed", 1)]
    [TestCase("ReadOnlyStructFieldRejected", """
        [UIBindData(nameof(TestView.Count), Target = "Count")]
        public readonly StructControl Widget;
        """, "OBFU108", "Widget", "Count", 1)]
    [TestCase("DiamondInterfaceTargetAmbiguous", """
        [UIBindData(nameof(TestView.Title), Target = "Value")]
        public IDiamondControl Widget;
        """, "OBFU108", "Widget", "Value", 1)]
    [TestCase("InvalidIdentifierTargetRejected", """
        [UIBindData(nameof(TestView.Title), Target = "a.b")]
        public CustomControl Widget;
        """, "OBFU107", "Widget", "Target", 1)]
    [TestCase("ErrorConstantTargetRejected", """
        [UIBindData(nameof(TestView.Title), Target = MissingConst)]
        public CustomControl Widget;
        """, "OBFU107", "Widget", "Target", 1)]
    [TestCase("TypeMismatchStringToColor", """
        [UIBindData(nameof(TestView.Title), Target = "color")]
        public CustomControl Widget;
        """, "OBFU104", "Widget", "color", 1)]
    [TestCase("TypeMismatchFormatToNonStringTarget", """
        [UIBindData(nameof(TestView.Count), Target = "color", Format = "{0}")]
        public CustomControl Widget;
        """, "OBFU104", "Widget", "color", 1)]
    [TestCase("TwoWayOnCustomControlRejected", """
        [UIBindData(nameof(TestView.Title), Target = "Caption", Mode = UIBindMode.TwoWay)]
        public CustomControl Widget;
        """, "OBFU103", "Widget", "Caption", 1)]
    [TestCase("TwoWayOnNonDefaultTargetRejected", """
        [UIBindData(nameof(TestView.Flag), Target = "interactable", Mode = UIBindMode.TwoWay)]
        public UnityEngine.UI.InputField Input;
        """, "OBFU103", "Input", "interactable", 1)]
    [TestCase("HidingNewPropertyOnDerivedInputRejectedForTwoWay", """
        [UIBindData(nameof(TestView.Title), Target = "text", Mode = UIBindMode.TwoWay)]
        public HidingInputField Input;
        """, "OBFU103", "Input", "text", 1)]
    public void UnityDiagnosticsReportExactIdMemberAndAttributeLine(
        string name, string fields, string expectedId, string expectedMember, string expectedTarget, int expectedLineOffset)
    {
        const string template = """
            using ObFramework.Core.ViewBinding;
            using ObFramework.Adapter.Unity.ViewBinding;
            using ObFramework.Plugins.UI;
            using UnityEngine;

            namespace MultiTargetDiagnostics
            {
                public struct MyColor { public byte R; }
                public interface ILeft { string Value { get; set; } }
                public interface IRight { string Value { get; set; } }
                public interface IDiamondControl : ILeft, IRight { }
                public struct StructControl { public int Count { get; set; } }
                public class BaseControl { public string Shadowed { get; set; } }
                public class DerivedControl : BaseControl { public new string Shadowed { get; } }
                public class HidingInputField : UnityEngine.UI.InputField { public new string text { get; set; } }
                public class CustomControl : MonoBehaviour
                {
                    public string Caption { get; set; }
                    public MyColor color { get; set; }
                    public string ReadOnlyProp { get; }
                    public string PrivateSetProp { get; private set; }
                    public int InitOnlyProp { get; init; }
                    public readonly string ReadOnlyField = "";
                    public static string StaticProp { get; set; }
                    protected string ProtectedProp { get; set; }
                    public void SetTitle(string v) { }
                }
                public interface ITestView { }
                public partial class TestView : AUIView
                {
                    [ObservableProperty] private string _title = "";
                    [ObservableProperty] private string _otherTitle = "";
                    [ObservableProperty] private MyColor _color;
                    [ObservableProperty] private MyColor _otherColor;
                    [ObservableProperty] private int _count;
                    [ObservableProperty] private bool _flag;
                    [RelayCommand] private void Submit() { }
                }
                [BindView(typeof(TestView), typeof(ITestView))]
                public partial class TestController : MonoBehaviour, ITestView
                {
            __MARKER__
                }
            }
            """;

        var markerLine = template.Split('\n').ToList().FindIndex(line => line.Contains("__MARKER__"));
        var normalizedFields = fields.Replace("\r\n", "\n").TrimEnd('\n');
        var source = template.Replace("__MARKER__", normalizedFields);

        var compilation = UnityBindingTestHarness.Generate(source, emit: false);
        Assert.That(compilation.GeneratorDiagnostics.Select(d => d.Id), Is.EqualTo(new[] { expectedId }),
            $"[{name}] diagnostics: {UnityBindingTestHarness.FormatDiagnostics(compilation.GeneratorDiagnostics)}");

        var diagnostic = compilation.GeneratorDiagnostics.Single();
        var message = diagnostic.GetMessage();
        Assert.That(message, Does.Contain(expectedMember), $"[{name}] message: {message}");
        Assert.That(message, Does.Contain(expectedTarget), $"[{name}] message: {message}");
        var actualLine = diagnostic.Location.GetLineSpan().StartLinePosition.Line;
        var expectedLine = markerLine + expectedLineOffset - 1;
        Assert.That(actualLine, Is.EqualTo(expectedLine), $"[{name}] expected line {expectedLine + 1}, got {actualLine + 1}: {diagnostic}");
    }

    [Test]
    public void UnityAuditRegressionsCoverInterfaceLivenessNaNKeywordRefStructFieldCollisionAndBindableTwoWay()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Reflection;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Adapter.Unity.ViewBinding;
            using ObFramework.Plugins.UI;
            using ObFramework.Plugins.Unity.UI;
            using UnityEngine;

            namespace MultiTargetUnityAuditSample
            {
                public interface ICaptionTarget { string Caption { get; set; } }

                public sealed class PlainCaptionTarget : ICaptionTarget
                {
                    public string Caption { get; set; }
                }

                public sealed class NativeCaptionTarget : MonoBehaviour, ICaptionTarget
                {
                    public string Caption { get; set; }
                }

                public sealed class AuditWidget : MonoBehaviour
                {
                    private float _ratio = 1f;
                    public int RatioWrites;
                    public float Ratio { get => _ratio; set { RatioWrites++; _ratio = value; } }

                    public string @event { get; set; }

                    public string LastSpanText;
                    public ReadOnlySpan<char> SpanText
                    {
                        get => LastSpanText.AsSpan();
                        set => LastSpanText = value.ToString();
                    }

                    public string FormattedCount { get; set; }
                }

                public sealed class NormalizingBindableString : IBindableProperty<string>
                {
                    private string _value;
                    private event Action<string> _changed;
                    public int SetCalls;
                    public int SetterAttempts;
                    public readonly List<Action<string>> SeenHandlers = new List<Action<string>>();
                    public NormalizingBindableString(string value) => _value = value;
                    public string Value
                    {
                        get => _value;
                        set
                        {
                            SetterAttempts++;
                            var normalized = (value ?? string.Empty).ToUpperInvariant();
                            if (_value == normalized) return;
                            _value = normalized;
                            SetCalls++;
                            _changed?.Invoke(_value);
                        }
                    }
                    public void SetWithoutEvent(string val) => _value = val;
                    public void Bind(Action<string> onEvent, bool trigger = false)
                    {
                        SeenHandlers.Add(onEvent);
                        if (trigger) onEvent(_value);
                        _changed += onEvent;
                    }
                    public void UnBind(Action<string> onEvent)
                    {
                        _changed -= onEvent;
                    }
                }

                public interface IAuditView { }

                public sealed class AuditArchitecture : AArchitecture<AuditArchitecture>
                {
                    protected override void Init() { }
                }

                public partial class AuditView : AUIView
                {
                    [ObservableProperty] private string _title = "Hello";
                    [ObservableProperty] private float _ratio = float.NaN;
                    [ObservableProperty] private IBindableProperty<int> _count;
                    public NormalizingBindableString Draft { get; } = new NormalizingBindableString("INIT");
                    public int EndEditCount;

                    public void RaiseRatio() => NotifyPropertyChanged(nameof(Ratio));
                    public void RaiseDraft() => NotifyPropertyChanged(nameof(Draft));

                    [RelayCommand]
                    private void EndEdit(string value) => EndEditCount++;
                }

                [BindView(typeof(AuditView), typeof(IAuditView))]
                public partial class AuditController : MonoBehaviour, IAuditView
                {
                    [UIBindData(nameof(AuditView.Title), Target = "Caption")]
                    public ICaptionTarget InterfaceTarget;
                    [UIBindData(nameof(AuditView.Title), Target = "Caption")]
                    public ICaptionTarget DestroyedTarget;

                    [UIBindData(nameof(AuditView.Ratio), Target = "Ratio")]
                    [UIBindData(nameof(AuditView.Title), Target = "event")]
                    [UIBindData(nameof(AuditView.Title), Target = "SpanText")]
                    [UIBindData(nameof(AuditView.Count), Target = "FormattedCount", Format = "C:{0}")]
                    public AuditWidget __value;

                    [UIBindData(nameof(AuditView.Draft), Target = "text", Mode = UIBindMode.TwoWay)]
                    [UIBindCommand(nameof(AuditView.EndEditCommand))]
                    public UnityEngine.UI.InputField DraftInput;
                }

                public static class Exercise
                {
                    private static void Require(bool condition, string message)
                    {
                        if (!condition) throw new InvalidOperationException(message);
                    }

                    public static void Run()
                    {
                        var architecture = AuditArchitecture.Interface;
                        try
                        {
                            var plain = new PlainCaptionTarget();
                            var destroyed = new NativeCaptionTarget { Destroyed = true };
                            var intBindable = new BindableProperty<int>(42);
                            var controller = new AuditController
                            {
                                InterfaceTarget = plain,
                                DestroyedTarget = destroyed,
                                __value = new AuditWidget(),
                                DraftInput = new UnityEngine.UI.InputField(),
                            };

                            var view = (AuditView)((IGeneratedViewBinding<IController>)controller).CreateView(architecture);
                            ((ICanSetArchitecture)view).SetArchitecture(architecture);

                            // Interface target, keyword target, ref struct target, null formatted bindable, __value field name
                            Require(destroyed.Caption == null, "destroyed interface target must be skipped");
                            Require(plain.Caption == "Hello", "plain interface target updated");
                            Require(controller.__value.@event == "Hello", "keyword target updated");
                            Require(controller.__value.LastSpanText == "Hello", "ReadOnlySpan<char> target updated without CS0306");
                            Require(controller.__value.FormattedCount == "", "null formatted bindable clears to empty string");

                            // NaN equality avoids redundant writes
                            Require(controller.__value.RatioWrites == 1 && float.IsNaN(controller.__value.Ratio), "initial NaN written once");
                            view.RaiseRatio();
                            Require(controller.__value.RatioWrites == 1, "repeated NaN refresh skipped redundant write");

                            // Formatted BindableProperty updates
                            view.Count = intBindable;
                            Require(controller.__value.FormattedCount == "C:42", "formatted bindable attached");
                            intBindable.Value = 99;
                            Require(controller.__value.FormattedCount == "C:99", "formatted bindable pushed");

                            // TwoWay explicit Target + BindableProperty + normalizing setter + no echo + command coexistence
                            Require(controller.DraftInput.text == "INIT" && view.Draft.SetterAttempts == 0, "initial refresh does not write back");
                            controller.DraftInput.text = "abc";
                            Require(view.Draft.Value == "ABC" && view.Draft.SetterAttempts == 1 && view.Draft.SetCalls == 1, "single writeback to normalizing bindable");
                            Require(controller.DraftInput.text == "ABC", "normalizing setter resynced control");

                            // View -> control refresh must not echo back into View setter or command
                            view.Draft.Value = "XYZ";
                            Require(controller.DraftInput.text == "XYZ", "View push reflected in control");
                            Require(view.Draft.SetterAttempts == 2 && view.EndEditCount == 0, "View push did not echo back or trigger command");

                            // Command on same InputField still fires on onEndEdit
                            controller.DraftInput.onEndEdit.Invoke("done");
                            Require(view.EndEditCount == 1, "command on same InputField fired once");

                            // Stale callback from prior cycle cannot reveal silent update
                            var disable = typeof(AuditController).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic)!;
                            var enable = typeof(AuditController).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic)!;
                            var staleHandler = view.Draft.SeenHandlers[0];
                            disable.Invoke(controller, null);
                            enable.Invoke(controller, null);
                            view.Draft.SetWithoutEvent("SECRET");
                            staleHandler("SECRET");
                            Require(controller.DraftInput.text == "XYZ", "expired cycle callback ignored");
                            Require(GeneratedUIBindingRuntime.Errors.Count == 0, "no runtime errors");
                        }
                        finally
                        {
                            architecture.Deinit();
                        }
                    }
                }
            }
            """;

        var compilation = UnityBindingTestHarness.Compile(source);
        Assert.That(UnityBindingTestHarness.FormatDiagnostics(compilation.GeneratorDiagnostics), Is.Empty);
        UnityBindingTestHarness.RunExercise(compilation, "MultiTargetUnityAuditSample.Exercise");
    }

    [TestCase("Godot", "Editable")]
    [TestCase("UnrealSharp", "IsEnabled")]
    public void PortableAuditRegressionsCoverInterfaceLivenessFieldCollisionAndDiagnostics(string engine, string inputInteractable)
    {
        bool godot = engine == "Godot";
        string native = godot ? "Godot" : "UnrealSharp.UMG";
        string root = godot ? "GodotObject" : "UObject";
        string rootNs = godot ? "Godot" : "UnrealSharp.CoreUObject";
        string node = godot ? "Node" : "UUserWidget";
        string input = godot ? "LineEdit" : "UEditableTextBox";
        string slider = godot ? "Slider" : "USlider";
        string runtime = godot ? "ObFramework.Plugins.Godot.UI" : "ObFramework.Plugins.UnrealSharp.UI";
        string usingRoot = godot ? "" : $"using {rootNs};";

        // 1. Runtime test: interface-typed native liveness + __value field + BindableProperty TwoWay echo guard.
        string runtimeSource = $$"""
            using System;
            using System.Collections.Generic;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Plugins.UI;
            using ObFramework.Plugins.UI.Controls;
            {{usingRoot}}
            using {{native}};

            namespace {{rootNs}}
            {
                public class {{root}} { public bool IsAlive = true; }
            }
            namespace {{native}}
            {
                public class {{node}} : {{root}} { }
                public class {{input}} : {{node}}
                {
                    private string _text = "";
                    public event Action<string> TextChanged;
                    public string Text { get => _text; set { _text = value; TextChanged?.Invoke(value); } }
                    public void SimulateInput(string value) { _text = value; TextChanged?.Invoke(value); }
                }
            }
            namespace {{runtime}}
            {
                public static class GeneratedUIBindingRuntime
                {
                    public static bool IsValid({{root}} control) => control != null && control.IsAlive;
                    public static Action BindChange({{input}} control, Action<string> callback)
                    {
                        control.TextChanged += callback;
                        return () => control.TextChanged -= callback;
                    }
                    public static void Report(Exception error) => throw error;
                }
            }
            namespace PortableAuditSample
            {
                public interface ICaption { string Caption { get; set; } }
                public sealed class NativeCaption : {{node}}, ICaption
                {
                    public int Writes;
                    private string _caption;
                    public string Caption { get => _caption; set { Writes++; _caption = value; } }
                }
                public sealed class PlainCaption : ICaption
                {
                    public int Writes;
                    private string _caption;
                    public string Caption { get => _caption; set { Writes++; _caption = value; } }
                }
                public sealed class TrackedString : IBindableProperty<string>
                {
                    private string _value;
                    private event Action<string> _changed;
                    public int SetterAttempts;
                    public int SetCalls;
                    public TrackedString(string value) => _value = value;
                    public string Value
                    {
                        get => _value;
                        set
                        {
                            SetterAttempts++;
                            if (_value == value) return;
                            _value = value;
                            SetCalls++;
                            _changed?.Invoke(_value);
                        }
                    }
                    public void SetWithoutEvent(string val) => _value = val;
                    public void Bind(Action<string> onEvent, bool trigger = false) { if (trigger) onEvent(_value); _changed += onEvent; }
                    public void UnBind(Action<string> onEvent) => _changed -= onEvent;
                }
                public interface IAuditWin { }
                public partial class AuditView : AUIView
                {
                    [ObservableProperty] private string _title = "V1";
                    public TrackedString Draft { get; } = new TrackedString("D0");
                }
                [BindView(typeof(AuditView), typeof(IAuditWin))]
                public partial class AuditWindow : {{node}}, IAuditWin
                {
                    [UIBindData(nameof(AuditView.Title), Target = "Caption")]
                    public ICaption NativeIface;
                    [UIBindData(nameof(AuditView.Title), Target = "Caption")]
                    public ICaption PlainIface;
                    [UIBindData(nameof(AuditView.Title), Target = "Caption")]
                    public PlainCaption __value;
                    [UIBindData(nameof(AuditView.Draft), Target = "Text", Mode = UIBindMode.TwoWay)]
                    public {{input}} DraftInput = new();
                }
                public static class Exercise
                {
                    private static void Require(bool ok, string msg) { if (!ok) throw new InvalidOperationException(msg); }
                    public static void Run()
                    {
                        var deadNative = new NativeCaption();
                        var plain = new PlainCaption();
                        var win = new AuditWindow { NativeIface = deadNative, PlainIface = plain, __value = new PlainCaption() };
                        var view = new AuditView();
                        var bindings = (IGeneratedUIBinding)win;
                        bindings.Attach(view);
                        bindings.RefreshBindings();

                        Require(deadNative.Writes == 1 && plain.Writes == 1 && win.__value.Writes == 1, "initial writes");
                        deadNative.IsAlive = false;
                        view.Title = "V2";
                        Require(deadNative.Writes == 1, "destroyed native object behind interface was skipped");
                        Require(plain.Caption == "V2" && win.__value.Caption == "V2", "plain interface and __value field updated");

                        Require(win.DraftInput.Text == "D0" && view.Draft.SetterAttempts == 0, "initial refresh did not write back");
                        win.DraftInput.SimulateInput("D1");
                        Require(view.Draft.Value == "D1" && view.Draft.SetterAttempts == 1 && view.Draft.SetCalls == 1, "TwoWay explicit writeback once");
                        view.Draft.Value = "D2";
                        Require(win.DraftInput.Text == "D2" && view.Draft.SetterAttempts == 2, "View push did not echo back");
                    }
                }
            }
            """;

        var (assembly, runtimeDiags) = CompilePortable(engine, runtimeSource);
        Assert.That(runtimeDiags, Is.Empty, string.Join(Environment.NewLine, runtimeDiags));
        InvokeRun(assembly, "PortableAuditSample.Exercise");

        // 2. Portable diagnostic coverage: OBFU103, OBFU104, OBFU105 (input/slider interactable + TwoWay), OBFU107, OBFU108.
        string diagSource = $$"""
            using ObFramework.Core.ViewBinding;
            using ObFramework.Plugins.UI;
            using ObFramework.Plugins.UI.Controls;
            using {{native}};
            namespace {{native}}
            {
                public class {{node}} { }
                public class {{input}} : {{node}} { public string Text { get; set; } public bool {{inputInteractable}} { get; set; } }
                public class {{slider}} : {{node}} { public float Value { get; set; } public bool {{inputInteractable}} { get; set; } }
                public class CustomWidget : {{node}} { public string Caption { get; set; } public string ReadOnly { get; } }
            }
            public interface IShop { }
            public partial class Shop : AUIView
            {
                [ObservableProperty] private string _title = "";
                [ObservableProperty] private int _count;
                [ObservableProperty] private bool _flag;
                [RelayCommand] private void Submit(string v) { }
                [RelayCommand] private void Adjust(float v) { }
            }
            [BindView(typeof(Shop), typeof(IShop))]
            public partial class Window : {{node}}, IShop
            {
                [UIBindData(nameof(Shop.Title), Target = "Caption", Mode = UIBindMode.TwoWay)]
                public CustomWidget CustomTwoWay;
                [UIBindData(nameof(Shop.Count), Target = "Caption")]
                public CustomWidget TypeMismatch;
                [UIBindData(nameof(Shop.Title), Target = "")]
                public CustomWidget EmptyTarget;
                [UIBindData(nameof(Shop.Title), Target = "ReadOnly")]
                public CustomWidget ReadOnlyTarget;
                [UIBindData(nameof(Shop.Flag), Target = "{{inputInteractable}}")]
                [UIBindCommand(nameof(Shop.SubmitCommand))]
                public {{input}} InputConflict;
                [UIBindData(nameof(Shop.Flag), Target = "{{inputInteractable}}")]
                [UIBindCommand(nameof(Shop.AdjustCommand))]
                public {{slider}} SliderConflict;
                [UIBindData(nameof(Shop.Title), Target = "Text", Mode = UIBindMode.TwoWay)]
                public {{input}} FirstInput;
                [UIBindData(nameof(Shop.Title), Target = "Text", Mode = UIBindMode.TwoWay)]
                public {{input}} SecondInput;
            }
            """;

        var (_, diags) = CompilePortable(engine, diagSource, emit: false);
        Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[]
        {
            "OBFU103", "OBFU104", "OBFU107", "OBFU108", "OBFU105", "OBFU105", "OBFU105"
        }), string.Join(Environment.NewLine, diags));
    }

    [Test]
    public void UnrealSharpCheckedStateAndFTextRejectIncompatibleExplicitBindings()
    {
        const string source = """
            using ObFramework.Core.ViewBinding;
            using ObFramework.Plugins.UI;
            using ObFramework.Plugins.UI.Controls;
            using UnrealSharp.UMG;
            namespace UnrealSharp.UMG
            {
                public enum ECheckBoxState { Unchecked, Checked }
                public struct FText { }
                public class UUserWidget { }
                public class UCheckBox : UUserWidget { public ECheckBoxState CheckedState { get; set; } }
                public class UTextBlock : UUserWidget { public FText Text { get; set; } }
                public class UEditableTextBox : UUserWidget { public FText Text { get; set; } }
            }
            public interface IUnrealWin { }
            public partial class UnrealView : AUIView
            {
                [ObservableProperty] private bool _flag;
                [ObservableProperty] private string _title = "";
                [ObservableProperty] private ECheckBoxState _state;
            }
            [BindView(typeof(UnrealView), typeof(IUnrealWin))]
            public partial class UnrealWindow : UUserWidget, IUnrealWin
            {
                [UIBindData(nameof(UnrealView.State), Target = "CheckedState")]
                public UCheckBox ValidOneWayState;
                [UIBindData(nameof(UnrealView.State), Target = "CheckedState", Mode = UIBindMode.TwoWay)]
                public UCheckBox InvalidTwoWayState;
                [UIBindData(nameof(UnrealView.Flag), Target = "CheckedState")]
                public UCheckBox InvalidOneWayBool;
                [UIBindData(nameof(UnrealView.Title), Target = "Text")]
                public UTextBlock InvalidFTextOneWay;
                [UIBindData(nameof(UnrealView.Title), Target = "Text", Mode = UIBindMode.TwoWay)]
                public UEditableTextBox InvalidFTextTwoWay;
            }
            """;

        var (_, diags) = CompilePortable("UnrealSharp", source, emit: false);
        Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[]
        {
            "OBFU103", "OBFU104", "OBFU104", "OBFU103"
        }), string.Join(Environment.NewLine, diags));
    }

    [TestCase("Godot", "Disabled")]
    [TestCase("UnrealSharp", "IsEnabled")]
    public void PortableDiagnosticsCatchDefaultExplicitConflictAndCommandInteractableConflict(string engine, string interactableTarget)
    {
        bool godot = engine == "Godot";
        string native = godot ? "Godot" : "UnrealSharp.UMG";
        string node = godot ? "Node" : "UUserWidget";
        string label = godot ? "Label" : "UTextBlock";
        string button = godot ? "Button" : "UButton";

        string source = $$"""
            using ObFramework.Core.ViewBinding;
            using ObFramework.Plugins.UI;
            using ObFramework.Plugins.UI.Controls;
            using {{native}};
            namespace {{native}}
            {
                public class {{node}} { }
                public class {{label}} { public string Text { get; set; } }
                public class {{button}} { public bool {{interactableTarget}} { get; set; } }
            }
            public interface IShop { }
            public partial class Shop : AUIView
            {
                [ObservableProperty] private string _title = "";
                [ObservableProperty] private string _other = "";
                [ObservableProperty] private bool _flag;
                [RelayCommand] private void Buy() { }
            }
            [BindView(typeof(Shop), typeof(IShop))]
            public partial class Window : {{node}}, IShop
            {
                [UIBindData(nameof(Shop.Title))]
                [UIBindData(nameof(Shop.Other), Target = "Text")]
                public {{label}} TitleLabel;

                [UIBindData(nameof(Shop.Flag), Target = "{{interactableTarget}}")]
                [UIBindCommand(nameof(Shop.BuyCommand))]
                public {{button}} BuyButton;
            }
            """;

        var (_, diagnostics) = CompilePortable(engine, source, emit: false);
        Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "OBFU105", "OBFU105" }),
            string.Join(Environment.NewLine, diagnostics));
        Assert.That(diagnostics[0].GetMessage(), Does.Contain("TitleLabel").And.Contain("Text"));
        Assert.That(diagnostics[1].GetMessage(), Does.Contain("BuyButton").And.Contain(interactableTarget));
    }

    [TestCase("Godot")]
    [TestCase("UnrealSharp")]
    public void PortableMissingBindViewStillReportedOnceForMultipleDataAttributes(string engine)
    {
        bool godot = engine == "Godot";
        string native = godot ? "Godot" : "UnrealSharp.UMG";
        string node = godot ? "Node" : "UUserWidget";
        string source = $$"""
            using ObFramework.Plugins.UI.Controls;
            namespace {{native}} { public class {{node}} { } }
            public partial class Window : {{native}}.{{node}}
            {
                [UIBindData("Title")]
                [UIBindData("Tint", Target = "Color")]
                public object Label;
            }
            """;

        var (_, diagnostics) = CompilePortable(engine, source, emit: false);
        Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "OBFU106" }));
    }

    private static (Assembly? Assembly, IReadOnlyList<Diagnostic> Diagnostics)
        CompilePortable(string engine, string source, bool emit = true)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.CSharp9);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Append(typeof(AUIView).Assembly.Location)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            $"MultiTarget_{engine}_{Guid.NewGuid():N}",
            new[] { CSharpSyntaxTree.ParseText(source, parseOptions) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        IIncrementalGenerator generator = engine == "Godot"
            ? new ObFramework.Generator.Godot.ViewBindingGenerator()
            : new ObFramework.Generator.UnrealSharp.ViewBindingGenerator();
        CSharpGeneratorDriver.Create(
                new ISourceGenerator[] { generator.AsSourceGenerator(), new CdeGenerator().AsSourceGenerator() },
                parseOptions: parseOptions)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        if (!emit)
            return (null, diagnostics);

        using var stream = new MemoryStream();
        var emitResult = output.Emit(stream);
        Assert.That(emitResult.Success, Is.True,
            string.Join(Environment.NewLine, emitResult.Diagnostics));
        return (Assembly.Load(stream.ToArray()), diagnostics);
    }

    private static void InvokeRun(Assembly? assembly, string typeName)
    {
        Assert.That(assembly, Is.Not.Null);
        var method = assembly!.GetType(typeName)!.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)!;
        try
        {
            method.Invoke(null, null);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        }
    }
}
