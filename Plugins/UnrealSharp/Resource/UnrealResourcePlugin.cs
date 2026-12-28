using ObFramework.Core.Plugins;
using ObFramework.Plugins.Resource;

namespace ObFramework.Plugins.UnrealSharp.Resource
{
    public sealed class UnrealResourcePlugin : AResourcePlugin
    {
        protected override void ConfigureBackend(IPluginContext plugins) => UseAdapter(new UnrealAssetAdapter());
    }
}
