using ObFramework.Core.Plugins;
using ObFramework.Plugins.Resource;

namespace ObFramework.Plugins.Godot.Resource
{
    public sealed class GodotResourcePlugin : AResourcePlugin
    {
        protected override void ConfigureBackend(IPluginContext plugins) => UseAdapter(new GodotAssetAdapter());
    }
}
