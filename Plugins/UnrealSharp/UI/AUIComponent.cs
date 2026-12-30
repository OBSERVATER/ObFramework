using UnrealSharp.UMG;
using ObFramework.Core;
using ObFramework.Plugins.UI;

namespace ObFramework.Plugins.UnrealSharp.UI
{
    /// <summary>A bindable native component with no independent window identity.</summary>
    public abstract partial class AUIComponent : UUserWidget, IUIComponent
    {
        private UIComponentGroup? _components;
        public abstract IArchitecture GetArchitecture();
        public UIComponentGroup Components => _components ??= new UIComponentGroup(this);
    }
}
