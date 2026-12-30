using ObFramework.Adapter.Unity.Core;
using ObFramework.Plugins.UI;

namespace ObFramework.Plugins.Unity.UI
{
    /// <summary>A bindable native component with no independent window identity.</summary>
    public abstract class AUIComponent : AViewController, IUIComponent
    {
        private UIComponentGroup? _components;
        public UIComponentGroup Components => _components ??= new UIComponentGroup(this);
    }
}
