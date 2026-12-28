using System.Collections.Generic;
using ObFramework.Utility.Enums;

namespace ObFramework.Core.Plugins.Ini
{
    public sealed class PluginManifest
    {
        public int SchemaVersion { get; set; } = 1;
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public EPayloadType PayloadType { get; set; }
        public EEngineKind Engine { get; set; }
        public string EntryType { get; set; } = string.Empty;
        public string Assembly { get; set; } = string.Empty;
        public string[] Dependencies { get; set; } = System.Array.Empty<string>();
        public int LoadOrder { get; set; }

        /// <summary>
        /// Core built-in plugin that cannot be disabled. The CLI rejects `plugin disable` for it and
        /// the generated registry always registers and configures it.
        /// </summary>
        public bool Required { get; set; }
        public Dictionary<string, string> DefaultConfigs { get; set; } = new Dictionary<string, string>();
        public Dictionary<string, string> ConfigRules { get; set; } = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
    }

}
