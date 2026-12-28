using System;
using ObFramework.Core.Plugins;
using ObFramework.Plugins.Resource;
using ObFramework.Plugins.UI;

namespace ObFramework.Plugins.Godot.UI
{
    public sealed class GodotUIPlugin : AUIPlugin
    {
        public GodotUIPlugin() { }

        public GodotUIPlugin(UIViewRegistry registry) : base(registry) { }

        protected override IUIAdapter CreateAdapter(IPluginContext plugins)
        {
            if (!plugins.TryGet<IResourceService>(out var resources))
                throw new InvalidOperationException("Godot UI requires the 'obf.resource' plugin. Enable it in plugins.ini.");
            return new GodotUIAdapter(resources, Registry).Connect();
        }
    }
}
