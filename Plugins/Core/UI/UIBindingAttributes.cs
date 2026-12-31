using System;
using ObFramework.Plugins.UI;

namespace ObFramework.Plugins.UI.Controls
{
    public enum UIBindMode
    {
        OneWay,
        TwoWay,
    }

    /// <summary>Binds a native control field to a business View property.</summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = true, Inherited = false)]
    public sealed class UIBindDataAttribute : Attribute
    {
        public UIBindDataAttribute(string viewProperty) =>
            ViewProperty = viewProperty ?? throw new ArgumentNullException(nameof(viewProperty));

        /// <summary>
        /// View property name or dotted path such as <c>"SelectedItem.Stats.Price"</c>.
        /// A missing intermediate value clears the target. For manually maintained View
        /// properties, raise PropertyChanged when replacing the value. Changes without
        /// notifications require an explicit RefreshBindings call.
        /// </summary>
        public string ViewProperty { get; }
        public UIBindMode Mode { get; set; }
        public string? Format { get; set; }
        /// <summary>Optional target property or field name on the native control.</summary>
        public string? Target { get; set; }
        /// <summary>Inverts a boolean source value for display, and reverses Toggle writeback when TwoWay.</summary>
        public bool Invert { get; set; }
        /// <summary>Value displayed when a boolean source is true (after Invert, if set).</summary>
        public object? TrueValue { get; set; }
        /// <summary>Value displayed when a boolean source is false (after Invert, if set).</summary>
        public object? FalseValue { get; set; }
        /// <summary>Alternating (enumKey, displayValue) pairs used to map an enum source value.</summary>
        public object[]? Map { get; set; }
        /// <summary>Fallback value when Map has no matching entry (or a nullable source is null).</summary>
        public object? DefaultValue { get; set; }
        /// <summary>Forward conversion method on the controller, or a static method on <see cref="ConverterType"/>.</summary>
        public string? Converter { get; set; }
        /// <summary>Reverse conversion method for TwoWay bindings (TControl -> TView or bool TryConvert(TControl, out TView)).</summary>
        public string? ConvertBack { get; set; }
        /// <summary>Optional type containing accessible static <see cref="Converter"/> / <see cref="ConvertBack"/> methods.</summary>
        public Type? ConverterType { get; set; }
    }

    /// <summary>Binds a native control field to a nested UI command on the business View.</summary>
    [AttributeUsage(AttributeTargets.Field, Inherited = false)]
    public sealed class UIBindCommandAttribute : Attribute
    {
        public UIBindCommandAttribute(string commandTypeName) =>
            CommandTypeName = commandTypeName ?? throw new ArgumentNullException(nameof(commandTypeName));

        public string CommandTypeName { get; }
    }

    /// <summary>Display-cycle callbacks implemented by the Godot and UnrealSharp generators.</summary>
    public interface IGeneratedUIBinding
    {
        void Attach(AUIView view);
        void RefreshBindings();
        void SuspendBindings();
        void Detach();
    }
}
