using System.Globalization;
using ObFramework.Core.Plugins;
using ObFramework.Plugins.UI;

namespace ObFramework.Test.Core.UI;

internal sealed class TestUIPlugin : AUIPlugin
{
    private readonly TestUIAdapter _adapter;

    public TestUIPlugin(TestUIAdapter adapter, int capacity = 10)
    {
        _adapter = adapter;
        Configure(new Dictionary<string, string> { ["CacheCapacity"] = capacity.ToString(CultureInfo.InvariantCulture) });
    }

    public bool Stopped { get; private set; }

    protected override bool OwnsAdapter => false;
    protected override IUIAdapter CreateAdapter(IPluginContext plugins) => _adapter;

    protected override Task ShutdownAdapterAsync(IUIAdapter adapter)
    {
        Stopped = true;
        return Task.CompletedTask;
    }
}
