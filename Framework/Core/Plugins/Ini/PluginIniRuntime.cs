using System;
using System.Collections.Generic;
using ObFramework.Utility.Ini;

namespace ObFramework.Core.Plugins.Ini
{
    public sealed class PluginIniRuntime
    {
        private const int SupportedSchemaVersion = 1;

        private const string MetaSectionName = "Meta";
        private const string PluginSectionPrefix = "Plugin:";
        private const string ConfigKeyPrefix = "Config.";

        private static readonly IReadOnlyDictionary<string, string> EmptyConfig =
            new Dictionary<string, string>(0, StringComparer.OrdinalIgnoreCase);

        private readonly List<PluginIniEntry> _entries = new List<PluginIniEntry>();
        private readonly Dictionary<string, PluginIniEntry> _entryMap = new(StringComparer.OrdinalIgnoreCase);

        public int SchemaVersion { get; } = SupportedSchemaVersion;
        public string GeneratedBy { get; } = string.Empty;
        public IReadOnlyList<PluginIniEntry> Entries => _entries;

        public PluginIniRuntime(string raw) : this(new IniDocument(raw))
        {
        }

        public PluginIniRuntime(IniDocument document)
        {
            if (document == null)
                throw new ArgumentNullException(nameof(document));

            foreach (var section in document.Sections)
            {
                if (string.Equals(section.Name, MetaSectionName, StringComparison.OrdinalIgnoreCase))
                {
                    (SchemaVersion, GeneratedBy) = ParseMetaSection(section);
                    continue;
                }

                if (!section.Name.StartsWith(PluginSectionPrefix, StringComparison.OrdinalIgnoreCase))
                    throw new FormatException($"Unknown section '[{section.Name}]' in plugins.ini.");

                string pluginId = section.Name.Substring(PluginSectionPrefix.Length).Trim();
                if (pluginId.Length == 0)
                    throw new FormatException($"Empty plugin id in section '[{section.Name}]'.");

                var entry = ParsePluginSection(pluginId, section);
                if (!_entryMap.TryAdd(pluginId, entry))
                    throw new FormatException($"Duplicate plugin id '{pluginId}' in plugins.ini.");

                _entries.Add(entry);
            }
        }

        public bool IsEnabled(string pluginId)
        {
            if (pluginId == null)
                throw new ArgumentNullException(nameof(pluginId));

            return _entryMap.TryGetValue(pluginId, out var entry) && entry.Enabled;
        }

        public bool TryGetEntry(string pluginId, out PluginIniEntry? entry)
        {
            if (pluginId == null)
                throw new ArgumentNullException(nameof(pluginId));

            return _entryMap.TryGetValue(pluginId, out entry);
        }

        public IReadOnlyDictionary<string, string> GetConfig(string pluginId)
        {
            if (pluginId == null)
                throw new ArgumentNullException(nameof(pluginId));

            return _entryMap.TryGetValue(pluginId, out var entry) ? entry.Config : EmptyConfig;
        }

        public string GetAssemblyPath(string pluginId, string fallback = "")
        {
            if (pluginId == null)
                throw new ArgumentNullException(nameof(pluginId));

            if (_entryMap.TryGetValue(pluginId, out var entry) && !string.IsNullOrEmpty(entry.Assembly))
                return entry.Assembly;

            return fallback;
        }

        public T Configure<T>(string pluginId, T plugin) where T : class, IPlugin
        {
            if (pluginId == null)
                throw new ArgumentNullException(nameof(pluginId));
            if (plugin == null)
                throw new ArgumentNullException(nameof(plugin));

            if (plugin is IPluginCanConfig configurable)
                configurable.Configure(GetConfig(pluginId));

            return plugin;
        }

        private static (int SchemaVersion, string GeneratedBy) ParseMetaSection(IniSection section)
        {
            var schemaVersion = SupportedSchemaVersion;
            var generatedBy = string.Empty;

            foreach (var kv in section.Entries)
            {
                if (string.Equals(kv.Key, "SchemaVersion", StringComparison.OrdinalIgnoreCase))
                {
                    if (!int.TryParse(kv.Value, out schemaVersion))
                        throw new FormatException($"Invalid SchemaVersion '{kv.Value}' in [{MetaSectionName}].");

                    if (schemaVersion != SupportedSchemaVersion)
                        throw new FormatException($"Unsupported plugins.ini SchemaVersion {schemaVersion}; expected {SupportedSchemaVersion}.");
                }
                else if (string.Equals(kv.Key, "GeneratedBy", StringComparison.OrdinalIgnoreCase))
                {
                    generatedBy = kv.Value;
                }
                else
                {
                    throw new FormatException($"Unknown key '{kv.Key}' in [{MetaSectionName}].");
                }
            }

            return (schemaVersion, generatedBy);
        }

        private static PluginIniEntry ParsePluginSection(string pluginId, IniSection section)
        {
            var hasEnabled = false;
            var enabled = false;
            var assembly = string.Empty;
            Dictionary<string, string>? config = null;

            foreach (var kv in section.Entries)
            {
                if (string.Equals(kv.Key, "Enabled", StringComparison.OrdinalIgnoreCase))
                {
                    if (!bool.TryParse(kv.Value, out enabled))
                        throw new FormatException($"Invalid boolean '{kv.Value}' for Enabled in '[{section.Name}]'.");

                    hasEnabled = true;
                }
                else if (string.Equals(kv.Key, "Assembly", StringComparison.OrdinalIgnoreCase))
                {
                    assembly = kv.Value;
                }
                else if (kv.Key.StartsWith(ConfigKeyPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    var configKey = kv.Key.Substring(ConfigKeyPrefix.Length).Trim();
                    if (configKey.Length == 0)
                        throw new FormatException($"Empty config key in '[{section.Name}]'.");

                    config ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (!config.TryAdd(configKey, kv.Value))
                        throw new FormatException($"Duplicate config key '{configKey}' in '[{section.Name}]'.");
                }
                else
                {
                    throw new FormatException($"Unknown key '{kv.Key}' in '[{section.Name}]'.");
                }
            }

            if (!hasEnabled)
                throw new FormatException($"Missing required key 'Enabled' in '[{section.Name}]'.");

            return new PluginIniEntry(pluginId, enabled, assembly, config ?? EmptyConfig);
        }
    }
}