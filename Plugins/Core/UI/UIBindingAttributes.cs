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

        public string ViewProperty { get; }
        public UIBindMode Mode { get; set; }
        public string? Format { get; set; }
        /// <summary>Optional target property or field name on the native control.</summary>
        public string? Target { get; set; }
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
