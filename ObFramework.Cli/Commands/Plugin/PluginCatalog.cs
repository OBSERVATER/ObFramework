using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using ObFramework.Core;
using ObFramework.Core.Plugins.Ini;

namespace ObFramework.Cli.Commands.Plugin;

public sealed record PluginItem(
    PluginManifest Manifest,
    bool IsBuiltin,
    bool IsEnabled,
    bool IsCompatible,
    string? DirectoryPath,
    string SourceLabel);

public static class PluginCatalog
{
    public const string ManifestFileName = "manifest.json";
    public const int SupportedSchemaVersion = 1;

    private static readonly JsonSerializerSettings JsonSettings = new()
    {
        MissingMemberHandling = MissingMemberHandling.Error,
        Converters = { new StringEnumConverter { AllowIntegerValues = false } }
    };

    public static IReadOnlyList<PluginItem> Scan(
        PluginContext ctx,
        bool includeIncompatible = false,
        IEnumerable<PluginManifest>? builtinOverride = null)
    {
        var disabledBuiltins = ctx.GetDisabledBuiltins();
        var byId = new Dictionary<string, PluginItem>(StringComparer.OrdinalIgnoreCase);

        foreach (var manifest in builtinOverride ?? LoadBuiltinManifests())
        {
            bool enabled = !disabledBuiltins.Contains(manifest.Id);
            AddChecked(byId, CreateItem(manifest, ctx.Engine, isBuiltin: true, enabled, null, $"builtin:{manifest.Id}"));
        }

        ScanDirectory(ctx.ActivePluginsDir, ctx.Engine, isEnabled: true, byId);
        ScanDirectory(ctx.DisabledPluginsDir, ctx.Engine, isEnabled: false, byId);

        return byId.Values
            .Where(item => includeIncompatible || item.IsCompatible)
            .OrderBy(item => item.Manifest.LoadOrder)
            .ThenBy(item => item.Manifest.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static PluginManifest ParseManifest(string json, string sourceLabel)
    {
        PluginManifest manifest;
        try
        {
            manifest = JsonConvert.DeserializeObject<PluginManifest>(json, JsonSettings)
                ?? throw new FormatException("Manifest evaluated to null.");
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Invalid manifest '{sourceLabel}': {ex.Message}", ex);
        }

        if (manifest.SchemaVersion != SupportedSchemaVersion)
            throw new FormatException($"'{sourceLabel}': unsupported schemaVersion {manifest.SchemaVersion}.");
        if (string.IsNullOrWhiteSpace(manifest.Id))
            throw new FormatException($"'{sourceLabel}': 'id' is required.");
        if (string.IsNullOrWhiteSpace(manifest.EntryType))
            throw new FormatException($"'{sourceLabel}': 'entryType' is required.");
        if (manifest.PayloadType == EPayloadType.DLL && string.IsNullOrWhiteSpace(manifest.Assembly))
            throw new FormatException($"'{sourceLabel}': 'assembly' is required for DLL payload.");

        manifest.Dependencies ??= Array.Empty<string>();
        manifest.DefaultConfigs ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        return manifest;
    }

    private static IReadOnlyList<PluginManifest> LoadBuiltinManifests()
    {
        var asm = typeof(PluginCatalog).Assembly;
        var list = new List<PluginManifest>();

        foreach (string resName in asm.GetManifestResourceNames())
        {
            if (!resName.EndsWith($".{ManifestFileName}", StringComparison.OrdinalIgnoreCase))
                continue;

            using var stream = asm.GetManifestResourceStream(resName)!;
            using var reader = new StreamReader(stream);
            list.Add(ParseManifest(reader.ReadToEnd(), resName));
        }

        return list;
    }

    private static void ScanDirectory(
        string rootDir,
        EEngineKind projectEngine,
        bool isEnabled,
        Dictionary<string, PluginItem> byId)
    {
        if (!Directory.Exists(rootDir))
            return;

        foreach (string dir in Directory.EnumerateDirectories(rootDir))
        {
            if (Path.GetFileName(dir).StartsWith('.'))
                continue;

            string manifestPath = Path.Combine(dir, ManifestFileName);
            if (!File.Exists(manifestPath))
                continue;

            var manifest = ParseManifest(File.ReadAllText(manifestPath), manifestPath);
            AddChecked(byId, CreateItem(manifest, projectEngine, isBuiltin: false, isEnabled, dir, manifestPath));
        }
    }

    private static PluginItem CreateItem(
        PluginManifest manifest,
        EEngineKind projectEngine,
        bool isBuiltin,
        bool isEnabled,
        string? dirPath,
        string sourceLabel)
    {
        bool compatible = manifest.Engine == EEngineKind.Any || manifest.Engine == projectEngine;
        return new PluginItem(manifest, isBuiltin, isEnabled, compatible, dirPath, sourceLabel);
    }

    private static void AddChecked(Dictionary<string, PluginItem> byId, PluginItem item)
    {
        if (byId.TryGetValue(item.Manifest.Id, out var existing))
            throw new InvalidOperationException($"Duplicate plugin id '{item.Manifest.Id}': '{existing.SourceLabel}' and '{item.SourceLabel}'.");

        byId.Add(item.Manifest.Id, item);
    }
}