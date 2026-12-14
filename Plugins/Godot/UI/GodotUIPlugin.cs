using System;
using ObFramework.Adapter.Godot.UI;
using ObFramework.Integrated.UI;
using ObFramework.Plugins.Core.Shared.Resource;

namespace ObFramework.Plugins.Godot.UI
{
    /// <summary>Godot UI plugin entry point used by the generated plugin registry.</summary>
    public sealed class GodotUIPlugin : UIPlugin
    {
        private readonly UIViewRegistry _registry;

        public GodotUIPlugin() : this(new UIViewRegistry())
        {
        }

        public GodotUIPlugin(UIViewRegistry registry) : base(BuildAdapter(registry))
        {
            _registry = registry;
        }

        public UIViewRegistry Registry => _registry;

        private static Func<ResourcePlugin?, IUIAdapter> BuildAdapter(UIViewRegistry registry)
        {
            if (registry == null)
                throw new ArgumentNullException(nameof(registry));

            return resources => resources == null
                ? throw new InvalidOperationException("Godot UI requires the 'obf.resource' plugin. Enable it in plugins.ini.")
                : (IUIAdapter)new GodotUIAdapter(resources, registry);
        }
    }
}
