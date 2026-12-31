using System;

namespace ObFramework.Adapter.Unity.ViewBinding
{
    /// <summary>
    /// Binds a serialized Unity control field to an observable business View property. The argument
    /// is the generated or View-authored property name, typically written as
    /// <c>[UIBindData(nameof(MyView.Title))]</c>.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = true, Inherited = false)]
    public sealed class UIBindDataAttribute : Attribute
    {
        public UIBindDataAttribute(string viewProperty)
        {
            ViewProperty = viewProperty ?? throw new ArgumentNullException(nameof(viewProperty));
        }

        /// <summary>
        /// View property name or dotted path such as <c>"SelectedItem.Stats.Price"</c>.
        /// A missing intermediate value clears the target. For manually maintained View
        /// properties, raise PropertyChanged when replacing the value. Changes without
        /// notifications require an explicit RefreshBindings call.
        /// </summary>
        public string ViewProperty { get; }

        /// <summary>Binding direction. Defaults to <see cref="UIBindMode.OneWay"/>.</summary>
        public UIBindMode Mode { get; set; } = UIBindMode.OneWay;

        /// <summary>
        /// Optional composite format string passed to <see cref="string.Format(string, object?)"/>
        /// when the bound property is displayed as text, for example <c>"{0:F1}"</c>.
        /// </summary>
        public string? Format { get; set; }

        /// <summary>
        /// Optional target property or field name on the native control (for example <c>"text"</c>,
        /// <c>"color"</c>, or <c>"interactable"</c>). When omitted, the generator uses the default
        /// mapping for known controls.
        /// </summary>
        public string? Target { get; set; }

        /// <summary>Inverts a boolean source value for display, and reverses Toggle writeback when TwoWay.</summary>
        public bool Invert { get; set; }

        /// <summary>Value displayed when a boolean source is true (after <see cref="Invert"/>, if set).</summary>
        public object? TrueValue { get; set; }

        /// <summary>Value displayed when a boolean source is false (after <see cref="Invert"/>, if set).</summary>
        public object? FalseValue { get; set; }

        /// <summary>Alternating <c>(enumKey, displayValue)</c> pairs used to map an enum source value.</summary>
        public object[]? Map { get; set; }

        /// <summary>Fallback value when <see cref="Map"/> has no matching entry (or a nullable source is null).</summary>
        public object? DefaultValue { get; set; }

        /// <summary>Forward conversion method on the controller, or a static method on <see cref="ConverterType"/>.</summary>
        public string? Converter { get; set; }

        /// <summary>Reverse conversion method for TwoWay bindings (<c>TControl -&gt; TView</c> or <c>bool TryConvert(TControl, out TView)</c>).</summary>
        public string? ConvertBack { get; set; }

        /// <summary>Optional type containing accessible static <see cref="Converter"/> / <see cref="ConvertBack"/> methods.</summary>
        public Type? ConverterType { get; set; }
    }
}
