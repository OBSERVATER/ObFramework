using System.Collections.Generic;

namespace ObFramework.Core.Plugins.Ini
{
    public sealed class PluginManifest
    {
        public int SchemaVersion { get; set; }
        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public EPayloadType PayloadType { get; set; }
        public EEngineKind Engine { get; set; }
        public string EntryType { get; set; }
        public string Assembly { get; set; }
        public string[] Dependencies { get; set; }
        public int LoadOrder { get; set; }
        public Dictionary<string, string> DefaultConfigs { get; set; }
    }

    public enum EPayloadType { SourceCode, DLL }
}