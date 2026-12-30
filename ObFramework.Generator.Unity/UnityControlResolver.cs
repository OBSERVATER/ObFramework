namespace ObFramework.Generator.Binding
{
    internal static class EngineBinding
    {
        internal const string NativeController = "UnityEngine.MonoBehaviour";
        internal const string NativeObject = "UnityEngine.Object";
        internal const string Controls = "ObFramework.Adapter.Unity.ViewBinding";
        internal const string CommandControls = "Button, InputField, TMP_InputField, Toggle, Slider";
        internal const string Runtime = "global::ObFramework.Plugins.Unity.UI.GeneratedUIBindingRuntime";

        internal static ControlKind ControlKindFor(string fullName)
        {
            switch (fullName)
            {
                case "UnityEngine.UI.Button":
                    return ControlKind.Button;
                case "UnityEngine.UI.Text":
                    return ControlKind.Text;
                case "UnityEngine.UI.InputField":
                    return ControlKind.InputField;
                case "UnityEngine.UI.Toggle":
                    return ControlKind.Toggle;
                case "UnityEngine.UI.Slider":
                    return ControlKind.Slider;
                case "TMPro.TMP_Text":
                    return ControlKind.Text;
                case "TMPro.TMP_InputField":
                    return ControlKind.InputField;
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
                    return "text";
                case ControlKind.Toggle:
                    return "isOn";
                case ControlKind.Slider:
                    return "value";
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
                    return "interactable";
                default:
                    return null;
            }
        }
    }
}
