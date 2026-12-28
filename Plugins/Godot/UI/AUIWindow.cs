using Godot;
using ObFramework.Core;
using ObFramework.Plugins.UI;

namespace ObFramework.Plugins.Godot.UI
{
    public abstract partial class AUIWindow : Control, IUIWindow
    {
        public abstract IArchitecture GetArchitecture();
        public abstract EUILevel Level { get; }
    }
}
