using System;
using Godot;
using ObFramework.Core;
using ObFramework.Integrated.UI;

namespace ObFramework.Adapter.Godot.ViewBinding
{
    /// <summary>Godot control operations used by the generated binding code.</summary>
    public static class GeneratedUIBindingRuntime
    {
        public static bool IsValid(GodotObject? control) => GodotObject.IsInstanceValid(control);

        public static Action BindCommand(Button control, Action callback)
        {
            Action handler = callback;
            control.Pressed += handler;
            return () => { if (IsValid(control)) control.Pressed -= handler; };
        }

        public static Action BindCommand(LineEdit control, Action<string> callback)
        {
            LineEdit.TextSubmittedEventHandler handler = callback.Invoke;
            control.TextSubmitted += handler;
            return () => { if (IsValid(control)) control.TextSubmitted -= handler; };
        }

        // Multiline editors commit when focus leaves, so Enter can insert a newline.
        public static Action BindCommand(TextEdit control, Action<string> callback)
        {
            void Commit() => callback(control.Text);
            control.FocusExited += Commit;
            return () => { if (IsValid(control)) control.FocusExited -= Commit; };
        }

        public static Action BindChange(TextEdit control, Action<string> callback)
        {
            void Changed() => callback(control.Text);
            control.TextChanged += Changed;
            return () => { if (IsValid(control)) control.TextChanged -= Changed; };
        }

        public static void SetInteractable(TextEdit control, bool value) => control.Editable = value;

        public static Action BindChange(LineEdit control, Action<string> callback)
        {
            LineEdit.TextChangedEventHandler handler = callback.Invoke;
            control.TextChanged += handler;
            return () => { if (IsValid(control)) control.TextChanged -= handler; };
        }

        public static Action BindCommand(BaseButton control, Action<bool> callback) => BindChange(control, callback);
        public static Action BindChange(BaseButton control, Action<bool> callback)
        {
            BaseButton.ToggledEventHandler handler = callback.Invoke;
            control.Toggled += handler;
            return () => { if (IsValid(control)) control.Toggled -= handler; };
        }

        public static Action BindCommand(Slider control, Action<float> callback) => BindChange(control, callback);
        public static Action BindChange(Slider control, Action<float> callback)
        {
            global::Godot.Range.ValueChangedEventHandler handler = value => callback((float)value);
            control.ValueChanged += handler;
            return () => { if (IsValid(control)) control.ValueChanged -= handler; };
        }

        public static void SetValue(Label control, string value)
        {
            if (control.Text != value) control.Text = value;
        }

        public static void SetValue(RichTextLabel control, string value)
        {
            if (control.Text != value) control.Text = value;
        }

        public static void SetValue(LineEdit control, string value)
        {
            if (control.Text != value) control.Text = value;
        }

        public static void SetValue(TextEdit control, string value)
        {
            if (control.Text != value) control.Text = value;
        }

        public static void SetValue(BaseButton control, bool value) => control.SetPressedNoSignal(value);
        public static void SetValue(Slider control, float value) => control.SetValueNoSignal(value);
        public static bool GetValue(BaseButton control) => control.ButtonPressed;
        public static float GetValue(Slider control) => (float)control.Value;

        public static void SetInteractable(BaseButton control, bool value) => control.Disabled = !value;
        public static void SetInteractable(LineEdit control, bool value) => control.Editable = value;
        public static void SetInteractable(Slider control, bool value) => control.Editable = value;

        public static void Send(Node context, AUIView view, ACommand command) => UIBindingDispatch.Send(view, command, Report);
        public static void SendAsync(Node context, AUIView view, AAsyncCommand command) =>
            _ = UIBindingDispatch.SendAsync(view, command, Report);

        public static void Report(Exception error) => GD.PushError(error.ToString());
    }
}
