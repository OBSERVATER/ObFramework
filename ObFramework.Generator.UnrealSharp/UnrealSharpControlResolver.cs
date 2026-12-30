namespace ObFramework.Generator.Binding
{
    internal static class EngineBinding
    {
        internal const string NativeController = "UnrealSharp.UMG.UUserWidget";
        internal const string NativeObject = "UnrealSharp.CoreUObject.UObject";
        internal const string Controls = "ObFramework.Plugins.UI.Controls";
        internal const string CommandControls = "UButton, UEditableText, UEditableTextBox, UMultiLineEditableText, UMultiLineEditableTextBox, UCheckBox, USlider";
        internal const string Runtime = "global::ObFramework.Plugins.UnrealSharp.UI.GeneratedUIBindingRuntime";

        internal static ControlKind ControlKindFor(string fullName)
        {
            switch (fullName)
            {
                case "UnrealSharp.UMG.UButton": return ControlKind.Button;
                case "UnrealSharp.UMG.URichTextBlock":
                case "UnrealSharp.UMG.UTextBlock": return ControlKind.Text;
                case "UnrealSharp.UMG.UMultiLineEditableTextBox":
                case "UnrealSharp.UMG.UMultiLineEditableText":
                case "UnrealSharp.UMG.UEditableText":
                case "UnrealSharp.UMG.UEditableTextBox": return ControlKind.InputField;
                case "UnrealSharp.UMG.UCheckBox": return ControlKind.Toggle;
                case "UnrealSharp.UMG.USlider": return ControlKind.Slider;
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
                    return "CheckedState";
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
                case ControlKind.InputField:
                case ControlKind.Toggle:
                case ControlKind.Slider:
                    return "IsEnabled";
                default:
                    return null;
            }
        }
    }
}
