using ObFramework.Plugins.UI;

namespace ObFramework.Plugins.Godot.UI
{
    public abstract partial class AUIWindow : AUIComponent, IUIWindow
    {
        public abstract EUILevel Level { get; }
    }
}
