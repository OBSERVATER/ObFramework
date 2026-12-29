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
        /// Controls whether this plugin is optional, development-only or required in every build.
        /// Omitted requirements default to <see cref="PluginRequirement.Optional"/>.
        /// </summary>
        public PluginRequirement Required { get; set; }
        public Dictionary<string, string> DefaultConfigs { get; set; } = new Dictionary<string, string>();
        public Dictionary<string, string> ConfigRules { get; set; } = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
    }

}
