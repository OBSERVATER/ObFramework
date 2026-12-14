namespace ObFramework.Core.Plugins
{
    internal sealed class PluginDescriptor
    {
        internal readonly IPlugin Plugin;
        internal IPluginContext Context = null!;
        internal bool Ready;
        internal bool Entered;

        internal PluginDescriptor(IPlugin plugin) => Plugin = plugin;
    }
}
