using ObFramework.UMG;
using ObFramework.Adapter.UnrealSharp.Diagnostics;
using ObFramework.Core;
using ObFramework.Integrated.UI;
using UnrealSharp;
using UnrealSharp.Core;
using UnrealSharp.UMG;
using UObject = UnrealSharp.CoreUObject.UObject;

namespace ObFramework.Adapter.UnrealSharp.UI;

/// <summary>UnrealSharp control operations used by the generated binding code.</summary>
public static class GeneratedUIBindingRuntime
{
    public static bool IsValid(UObject? control) => control is { IsDestroyed: false };

    public static Action BindCommand(UButton control, Action callback) =>
        Bind(control, () => control.OnClicked, relay =>
        {
            relay.Clicked = callback;
            return relay.RelayClick;
        });

    public static Action BindCommand(UEditableTextBox control, Action<string> callback) =>
        Bind(control, () => control.OnTextCommitted, relay =>
        {
            relay.TextCommitted = callback;
            return relay.RelayTextCommitted;
        });

    public static Action BindChange(UEditableTextBox control, Action<string> callback) =>
        Bind(control, () => control.OnTextChanged, relay =>
        {
            relay.TextChanged = callback;
            return relay.RelayTextChanged;
        });

    public static Action BindCommand(UEditableText control, Action<string> callback) =>
        Bind(control, () => control.OnTextCommitted, relay =>
        {
            relay.TextCommitted = callback;
            return relay.RelayTextCommitted;
        });

    public static Action BindChange(UEditableText control, Action<string> callback) =>
        Bind(control, () => control.OnTextChanged, relay =>
        {
            relay.TextChanged = callback;
            return relay.RelayTextChanged;
        });

    public static Action BindCommand(UMultiLineEditableText control, Action<string> callback) =>
        Bind(control, () => control.OnTextCommitted, relay =>
        {
            relay.TextCommitted = callback;
            return relay.RelayTextCommitted;
        });

    public static Action BindChange(UMultiLineEditableText control, Action<string> callback) =>
        Bind(control, () => control.OnTextChanged, relay =>
        {
            relay.TextChanged = callback;
            return relay.RelayTextChanged;
        });

    public static Action BindCommand(UMultiLineEditableTextBox control, Action<string> callback) =>
        Bind(control, () => control.OnTextCommitted, relay =>
        {
            relay.TextCommitted = callback;
            return relay.RelayTextCommitted;
        });

    public static Action BindChange(UMultiLineEditableTextBox control, Action<string> callback) =>
        Bind(control, () => control.OnTextChanged, relay =>
        {
            relay.TextChanged = callback;
            return relay.RelayTextChanged;
        });

    public static Action BindCommand(UCheckBox control, Action<bool> callback) => BindChange(control, callback);
    public static Action BindChange(UCheckBox control, Action<bool> callback) =>
        Bind(control, () => control.OnCheckStateChanged, relay =>
        {
            relay.CheckedChanged = callback;
            return relay.RelayCheckedChanged;
        });

    public static Action BindCommand(USlider control, Action<float> callback) => BindChange(control, callback);
    public static Action BindChange(USlider control, Action<float> callback) =>
        Bind(control, () => control.OnValueChanged, relay =>
        {
            relay.ValueChanged = callback;
            return relay.RelayValueChanged;
        });

    private static Action Bind<TDelegate>(UWidget control, Func<TMulticastDelegate<TDelegate>> signal,
        Func<UObFrameworkUIBindingRelay, TDelegate> initialize) where TDelegate : Delegate
    {
        var relay = UObject.NewObject<UObFrameworkUIBindingRelay>(control);
        var handle = new TStrongObjectPtr<UObject>(relay);
        TDelegate listener;
        try
        {
            listener = initialize(relay);
            signal().Add(listener);
        }
        catch
        {
            relay.ClearCallbacks();
            handle.Dispose();
            throw;
        }

        return () =>
        {
            try
            {
                if (IsValid(control) && IsValid(relay)) signal().Remove(listener);
            }
            finally
            {
                relay.ClearCallbacks();
                handle.Dispose();
            }
        };
    }

    public static void SetValue(UTextBlock control, string value)
    {
        using var current = control.Text;
        if (current.ToString() == value) return;
        using var text = new FText(value);
        control.Text = text;
    }

    public static void SetValue(URichTextBlock control, string value)
    {
        using var current = control.Text;
        if (current.ToString() == value) return;
        using var text = new FText(value);
        control.Text = text;
    }

    public static void SetValue(UEditableTextBox control, string value)
    {
        using var current = control.Text;
        if (current.ToString() == value) return;
        using var text = new FText(value);
        control.Text = text;
    }

    public static void SetValue(UEditableText control, string value)
    {
        using var current = control.Text;
        if (current.ToString() == value) return;
        using var text = new FText(value);
        control.Text = text;
    }

    public static void SetValue(UMultiLineEditableText control, string value)
    {
        using var current = control.Text;
        if (current.ToString() == value) return;
        using var text = new FText(value);
        control.Text = text;
    }

    public static void SetValue(UMultiLineEditableTextBox control, string value)
    {
        using var current = control.Text;
        if (current.ToString() == value) return;
        using var text = new FText(value);
        control.Text = text;
    }

    public static void SetValue(UCheckBox control, bool value)
    {
        if (control.IsChecked() != value) control.SetIsChecked(value);
    }

    public static void SetValue(USlider control, float value)
    {
        if (control.Value != value) control.Value = value;
    }

    public static bool GetValue(UCheckBox control) => control.IsChecked();
    public static float GetValue(USlider control) => control.Value;
    public static void SetInteractable(UWidget control, bool value)
    {
        if (control.IsEnabled != value) control.IsEnabled = value;
    }

    public static void Send(UUserWidget context, AUIView view, ACommand command) => UIBindingDispatch.Send(view, command, Report);
    public static void SendAsync(UUserWidget context, AUIView view, AAsyncCommand command) =>
        _ = UIBindingDispatch.SendAsync(view, command, Report);

    public static void Report(Exception error) => ObFLog.LogError(error.ToString());
}
