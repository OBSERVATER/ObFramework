namespace ObFramework.Generator.Binding
{
    internal static class EngineBinding
    {
        internal const string NativeController = "Godot.Node";
        internal const string NativeObject = "Godot.GodotObject";
        internal const string Controls = "ObFramework.Plugins.UI.Controls";
        internal const string CommandControls = "Button, LineEdit, TextEdit, CheckBox, CheckButton, Slider";
        internal const string Runtime = "global::ObFramework.Plugins.Godot.UI.GeneratedUIBindingRuntime";

        internal static ControlKind ControlKindFor(string fullName)
        {
            switch (fullName)
            {
                case "Godot.Button": return ControlKind.Button;
                case "Godot.RichTextLabel":
                case "Godot.Label": return ControlKind.Text;
                case "Godot.TextEdit":
                case "Godot.LineEdit": return ControlKind.InputField;
                case "Godot.CheckBox":
                case "Godot.CheckButton": return ControlKind.Toggle;
                case "Godot.Slider": return ControlKind.Slider;
                default:
                    return ControlKind.None;
            }
        }

        internal static string? DefaultTargetFor(ControlKind control)
        {
            switch (control)
            {
                case ControlKind.Text:
                case ControlKind.InputField:
                    return "Text";
                case ControlKind.Toggle:
                    return "ButtonPressed";
                case ControlKind.Slider:
                    return "Value";
                default:
                    return null;
            }
        }

        internal static string? InteractableTargetFor(ControlKind control)
        {
            switch (control)
            {
                case ControlKind.Button:
                case ControlKind.Toggle:
                    return "Disabled";
                case ControlKind.InputField:
                case ControlKind.Slider:
                    return "Editable";
                default:
                    return null;
            }
        }
    }
}
