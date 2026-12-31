namespace ObFramework.Test.Generator;

/// <summary>Shared event sources for the Godot and UnrealSharp binding generators.</summary>
internal sealed class PortableControls(string engine)
{
    private readonly bool _godot = engine == "Godot";

    public string Native => _godot ? "Godot" : "UnrealSharp.UMG";
    private string Root => _godot ? "GodotObject" : "UObject";
    private string RootNs => _godot ? "Godot" : "UnrealSharp.CoreUObject";
    public string Node => _godot ? "Node" : "UUserWidget";
    public string BaseWidget => _godot ? "CanvasItem" : "UWidget";
    public string Label => _godot ? "Label" : "UTextBlock";
    public string Input => _godot ? "LineEdit" : "UEditableTextBox";
    public string Button => _godot ? "Button" : "UButton";
    public string Slider => _godot ? "Slider" : "USlider";
    public string ColorProp => _godot ? "Modulate" : "ColorAndOpacity";
    public string VisibleProp => _godot ? "Visible" : "IsEnabled";
    private string Runtime => _godot ? "ObFramework.Plugins.Godot.UI" : "ObFramework.Plugins.UnrealSharp.UI";
    public string Toggle => _godot ? "CheckBox" : "UCheckBox";

    public string Source => $$"""
        using System;
        using ObFramework.Core;
        using ObFramework.Plugins.UI;
        {{(_godot ? "" : $"using {RootNs};")}}
        using {{Native}};

        namespace {{RootNs}}
        {
            public class {{Root}} { public bool IsAlive = true; }
        }

        namespace {{Native}}
        {
            public struct EngineColor : IEquatable<EngineColor>
            {
                public readonly int Value;
                public EngineColor(int value) => Value = value;
                public bool Equals(EngineColor other) => Value == other.Value;
                public override bool Equals(object obj) => obj is EngineColor other && Equals(other);
                public override int GetHashCode() => Value;
            }

            public class {{Node}} : {{Root}} { }

            public class {{BaseWidget}} : {{Node}}
            {
                // Count adapter calls separately from actual writes, even for equal values.
                public int SetCalls;
                private EngineColor _color;
                private bool _flag;
                public int ColorWrites;
                public int FlagWrites;

                public EngineColor {{ColorProp}} { get => _color; set { ColorWrites++; _color = value; } }
                public bool {{VisibleProp}} { get => _flag; set { FlagWrites++; _flag = value; } }
            }

            public class {{Label}} : {{BaseWidget}}
            {
                public string Text = "";
                public int TextWrites;
            }

            public class {{Input}} : {{BaseWidget}}
            {
                private string _text = "";
                public event Action<string> TextChanged;
                public string Text
                {
                    get => _text;
                    set { _text = value; TextChanged?.Invoke(value); }
                }
                public void SimulateInput(string value) { _text = value; TextChanged?.Invoke(value); }
            }

            public class {{Slider}} : {{BaseWidget}}
            {
                private double _value;
                public event Action<float> ValueChanged;
                public double Value
                {
                    get => _value;
                    set { _value = value; ValueChanged?.Invoke((float)value); }
                }
                public void SimulateDrag(float value) { _value = value; ValueChanged?.Invoke(value); }
            }

            public class {{Button}} : {{BaseWidget}}
            {
                public bool Interactable = true;
                public event Action Clicked;
                public void Press() => Clicked?.Invoke();
            }

            public class {{Toggle}} : {{BaseWidget}}
            {
                public bool Value;
                public event Action<bool> Toggled;
                public void SimulateToggle(bool value) { Value = value; Toggled?.Invoke(value); }
            }
        }

        namespace {{Runtime}}
        {
            public static class GeneratedUIBindingRuntime
            {
                public static bool IsValid({{Root}} control) => control != null && control.IsAlive;
                public static Action BindChange({{Input}} control, Action<string> callback)
                {
                    control.TextChanged += callback;
                    return () => control.TextChanged -= callback;
                }
                public static Action BindChange({{Slider}} control, Action<float> callback)
                {
                    control.ValueChanged += callback;
                    return () => control.ValueChanged -= callback;
                }
                public static Action BindChange({{Toggle}} control, Action<bool> callback)
                {
                    control.Toggled += callback;
                    return () => control.Toggled -= callback;
                }
                public static Action BindCommand({{Button}} control, Action callback)
                {
                    control.Clicked += callback;
                    return () => control.Clicked -= callback;
                }
                public static void SetValue({{Label}} control, string value)
                {
                    control.SetCalls++;
                    if (control.Text != value) { control.TextWrites++; control.Text = value; }
                }
                public static void SetValue({{Input}} control, string value)
                {
                    control.SetCalls++;
                    if (control.Text != value) control.Text = value;
                }
                public static void SetValue({{Slider}} control, float value)
                {
                    control.SetCalls++;
                    if (Math.Abs(control.Value - value) > 0.0001) control.Value = value;
                }
                public static void SetValue({{Toggle}} control, bool value)
                {
                    control.SetCalls++;
                    control.Value = value;
                }
                public static bool GetValue({{Toggle}} control) => control.Value;
                public static float GetValue({{Slider}} control) => (float)control.Value;
                public static void SetInteractable({{Button}} control, bool value) => control.Interactable = value;
                public static void Send({{Node}} window, AUIView view, ACommand command) =>
                    UIBindingDispatch.Send(view, command, Report);
                public static void Report(Exception error) => throw error;
            }
        }
        """;
}
