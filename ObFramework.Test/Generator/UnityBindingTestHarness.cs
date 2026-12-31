using Microsoft.CodeAnalysis;

namespace ObFramework.Test.Generator;

internal static class UnityBindingTestHarness
{
    /// <summary>Stub engine + adapter surface used by generated code (only the members it uses).</summary>
    public const string SurfaceSource = """
        using System;
        using ObFramework.Core;
        using ObFramework.Plugins.UI;

        namespace UnityEngine
        {
            public class Object
            {
                public bool Destroyed;
                public static bool operator ==(Object left, Object right) =>
                    ReferenceEquals(left, right) || (left is null && right.Destroyed) || (right is null && left.Destroyed);
                public static bool operator !=(Object left, Object right) => !(left == right);
                public override bool Equals(object obj) => ReferenceEquals(this, obj);
                public override int GetHashCode() => 0;
            }
            public class Component : Object { }
            public class Behaviour : Component { public bool isActiveAndEnabled = true; }
            public class MonoBehaviour : Behaviour { }
            public class GameObject : Object { }
            public static class Debug
            {
                public static void LogException(Exception exception) { }
                public static void LogException(Exception exception, Object context) { }
            }
        }

        namespace UnityEngine.Events
        {
            using System.Collections.Generic;

            public delegate void UnityAction();
            public delegate void UnityAction<T>(T value);

            public class UnityEvent
            {
                private readonly List<UnityAction> _calls = new List<UnityAction>();
                public void AddListener(UnityAction call) { if (!_calls.Contains(call)) _calls.Add(call); }
                public void RemoveListener(UnityAction call) => _calls.Remove(call);
                public void Invoke() { foreach (var call in _calls.ToArray()) call(); }
            }

            public class UnityEvent<T>
            {
                private readonly List<UnityAction<T>> _calls = new List<UnityAction<T>>();
                public void AddListener(UnityAction<T> call) { if (!_calls.Contains(call)) _calls.Add(call); }
                public void RemoveListener(UnityAction<T> call) => _calls.Remove(call);
                public void Invoke(T value) { foreach (var call in _calls.ToArray()) call(value); }
            }
        }

        namespace UnityEngine.UI
        {
            using UnityEngine.Events;

            public class Selectable : MonoBehaviour
            {
                public bool interactable;
            }

            public class Button : Selectable
            {
                public class ButtonClickedEvent : UnityEvent { }
                public ButtonClickedEvent onClick = new ButtonClickedEvent();
            }

            public class Text : MonoBehaviour
            {
                public string text;
            }

            public class InputField : Selectable
            {
                public class OnChangeEvent : UnityEvent<string> { }
                public class SubmitEvent : UnityEvent<string> { }
                private string _text;
                public string text
                {
                    get => _text;
                    set
                    {
                        if (_text == value) return;
                        _text = value;
                        onValueChanged.Invoke(value);
                    }
                }
                public OnChangeEvent onValueChanged = new OnChangeEvent();
                public SubmitEvent onEndEdit = new SubmitEvent();
            }

            public class Toggle : Selectable
            {
                public class ToggleEvent : UnityEvent<bool> { }
                private bool _isOn;
                public bool isOn
                {
                    get => _isOn;
                    set
                    {
                        if (_isOn == value) return;
                        _isOn = value;
                        onValueChanged.Invoke(value);
                    }
                }
                public ToggleEvent onValueChanged = new ToggleEvent();
            }

            public class Slider : Selectable
            {
                public class SliderEvent : UnityEvent<float> { }
                private float _value;
                public float value
                {
                    get => _value;
                    set
                    {
                        if (_value == value) return;
                        _value = value;
                        onValueChanged.Invoke(value);
                    }
                }
                public SliderEvent onValueChanged = new SliderEvent();
            }
        }

        namespace TMPro
        {
            using UnityEngine.Events;

            public class TMP_Text : UnityEngine.MonoBehaviour
            {
                public string text;
            }

            public class TMP_InputField : UnityEngine.UI.Selectable
            {
                public class OnChangeEvent : UnityEvent<string> { }
                public class SubmitEvent : UnityEvent<string> { }
                private string _text;
                public string text
                {
                    get => _text;
                    set
                    {
                        if (_text == value) return;
                        _text = value;
                        onValueChanged.Invoke(value);
                    }
                }
                public OnChangeEvent onValueChanged = new OnChangeEvent();
                public SubmitEvent onEndEdit = new SubmitEvent();
            }
        }

        namespace ObFramework.Adapter.Unity.ViewBinding
        {

            public interface IGeneratedUIBinding
            {
                void RefreshBindings();
            }

            /// <summary>The parent supplies the View. Scene and prefab scans must skip this controller.</summary>
            public interface IParentBoundComponent { }

            public enum UIBindMode
            {
                OneWay = 0,
                TwoWay = 1,
            }

            [AttributeUsage(AttributeTargets.Field, AllowMultiple = true, Inherited = false)]
            public sealed class UIBindDataAttribute : Attribute
            {
                public UIBindDataAttribute(string viewProperty) { ViewProperty = viewProperty; }
                public string ViewProperty { get; }
                public UIBindMode Mode { get; set; }
                public string Format { get; set; }
                public string Target { get; set; }
                public bool Invert { get; set; }
                public object TrueValue { get; set; }
                public object FalseValue { get; set; }
                public object[] Map { get; set; }
                public object DefaultValue { get; set; }
                public string Converter { get; set; }
                public string ConvertBack { get; set; }
                public Type ConverterType { get; set; }
            }

            [AttributeUsage(AttributeTargets.Field, AllowMultiple = true, Inherited = false)]
            public sealed class UIBindComponentEventAttribute : Attribute
            {
                public UIBindComponentEventAttribute(string eventName, string commandTypeName)
                {
                    EventName = eventName;
                    CommandTypeName = commandTypeName;
                }
                public string EventName { get; }
                public string CommandTypeName { get; }
            }

            [AttributeUsage(AttributeTargets.Field)]
            public sealed class UIBindCommandAttribute : Attribute
            {
                public UIBindCommandAttribute(string commandTypeName) { CommandTypeName = commandTypeName; }
                public string CommandTypeName { get; }
                public string CanExecute { get; set; }
            }

            public static class GeneratedViewBinding
            {
                public static void OnEnable(UnityEngine.MonoBehaviour controller) { }
                public static void OnDisable(UnityEngine.MonoBehaviour controller) { }
                public static void OnDestroy(UnityEngine.MonoBehaviour controller) { }
                public static void Refresh(UnityEngine.MonoBehaviour controller)
                    => (controller as IGeneratedUIBinding)?.RefreshBindings();
            }

        }

        namespace ObFramework.Plugins.Unity.UI
        {
            /// <summary>
            /// Test double for the engine boundary. It mirrors the real implementation: dispatch through
            /// View.GetArchitecture(), count calls and capture reported exceptions instead of logging.
            /// </summary>
            public static class GeneratedUIBindingRuntime
            {
                public static int SyncSent;
                public static int AsyncSent;
                public static readonly System.Collections.Generic.List<Exception> Errors =
                    new System.Collections.Generic.List<Exception>();

                public static void Send(UnityEngine.MonoBehaviour context, AUIView view, ACommand command)
                {
                    SyncSent++;
                    try { view.GetArchitecture().SendCommand(command); }
                    catch (Exception error) { Report(context, error); }
                }

                public static void SendAsync(UnityEngine.MonoBehaviour context, AUIView view, AAsyncCommand command)
                {
                    AsyncSent++;
                    _ = RunAsync(context, view, command);
                }

                private static async System.Threading.Tasks.Task RunAsync(UnityEngine.MonoBehaviour context, AUIView view, AAsyncCommand command)
                {
                    try { await view.GetArchitecture().SendCommandAsync(command); }
                    catch (Exception error) { Report(context, error); }
                }

                public static void Report(UnityEngine.MonoBehaviour context, Exception error) => Errors.Add(error);
            }
        }
        """;

    public static BindingCompilation Generate(string source, bool emit = true, bool nullable = false)
        => BindingTestHarness.Generate("Unity", source, emit, nullable);

    public static BindingCompilation Compile(string source) => BindingTestHarness.Compile("Unity", source);

    public static void RunExercise(BindingCompilation compilation, string typeName)
        => BindingTestHarness.RunExercise(compilation, typeName);

    public static string FormatDiagnostics(IEnumerable<Diagnostic> diagnostics)
        => BindingTestHarness.FormatDiagnostics(diagnostics);
}
