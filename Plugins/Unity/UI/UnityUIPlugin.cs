using ObFramework.Core.Plugins;
using ObFramework.Plugins.Resource;
using ObFramework.Plugins.UI;

namespace ObFramework.Plugins.Unity.UI
{
    public sealed class UnityUIPlugin : AUIPlugin
    {
        public UnityUIPlugin() { }

        public UnityUIPlugin(UIViewRegistry registry) : base(registry) { }

        protected override IUIAdapter CreateAdapter(IPluginContext plugins)
        {
            // Unity defers missing resource errors until a view needs loading.
            plugins.TryGet<IResourceService>(out var resources);
            return new UnityUIAdapter(resources, Registry).Connect();
        }
    }
}
