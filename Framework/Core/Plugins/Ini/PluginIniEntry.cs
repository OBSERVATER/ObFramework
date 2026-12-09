using System.Collections.Generic;

namespace ObFramework.Core.Plugins.Ini
{
    public sealed class PluginIniEntry
    {
        public string Id { get; }
        public bool Enabled { get; }
        public string Assembly { get; }
        public IReadOnlyDictionary<string, string> Config { get; }
        public PluginIniEntry(string id, bool enabled, string assembly, IReadOnlyDictionary<string, string> config)
        {
            Id = id;
            Enabled = enabled;
            Assembly = assembly;
            Config = config;
        }
    }
}