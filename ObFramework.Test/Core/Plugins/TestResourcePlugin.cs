using ObFramework.Core.Plugins;
using ObFramework.Plugins.Resource;

namespace ObFramework.Test.Core.Plugins;

internal sealed class TestResourcePlugin(IAssetAdapter<int> adapter) : AResourcePlugin
{
    protected override void ConfigureBackend(IPluginContext plugins) => UseAdapter(adapter);
}
