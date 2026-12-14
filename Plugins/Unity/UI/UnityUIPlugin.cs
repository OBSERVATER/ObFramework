using System;
using ObFramework.Adapter.Unity.UI;
using ObFramework.Integrated.UI;
using ObFramework.Plugins.Core.Shared.Resource;

namespace ObFramework.Plugins.Unity.UI
{
    /// <summary>
    /// Unity UI plugin entry point. Constructing it from manifest.json keeps the generated registry
    /// the single plugin source while the engine adapter still owns native objects.
    /// </summary>
    public sealed class UnityUIPlugin : UIPlugin
    {
        private readonly UIViewRegistry _registry;

        public UnityUIPlugin() : this(new UIViewRegistry())
        {
        }

        public UnityUIPlugin(UIViewRegistry registry) : base(BuildAdapter(registry))
        {
            _registry = registry;
        }

        /// <summary>Registration surface for hand-written and generated View registrations.</summary>
        public UIViewRegistry Registry => _registry;

        private static Func<ResourcePlugin?, IUIAdapter> BuildAdapter(UIViewRegistry registry)
        {
            if (registry == null)
                throw new ArgumentNullException(nameof(registry));

            // Missing resource support is reported when a view is opened, not at startup: Unity
            // resource loading is project-supplied and starts disabled in fresh projects.
            return resources => new UnityUIAdapter(resources, registry);
        }
    }
}
