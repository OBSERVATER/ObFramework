using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using ObFramework.Core;
using ObFramework.Core.Plugins.Ini;
using ObFramework.Utility.Enums;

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

    /// <summary>Logical-name prefix used by the CLI csproj for Plugins/**/manifest.json.</summary>
    public const string BuiltinManifestsResourcePrefix = "ObFramework.Cli.BuiltinManifests";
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
        var byKey = new Dictionary<string, PluginItem>(StringComparer.OrdinalIgnoreCase);

        foreach (var manifest in builtinOverride ?? LoadBuiltinManifests())
        {
            bool compatible = IsCompatible(manifest, ctx.Engine);

            // Filter incompatible built-ins before duplicate detection: the same logical id (for
            // example obf.ui) is shipped once per engine, so only one of them belongs to a project.
            if (!compatible && !includeIncompatible)
                continue;

            // Required core plugins ignore the disabled list: they are always registered.
            bool enabled = manifest.Required || !disabledBuiltins.Contains(manifest.Id);
            string key = includeIncompatible ? BuiltinKey(manifest) : manifest.Id;
            AddChecked(byKey, key, CreateItem(manifest, ctx.Engine, isBuiltin: true, enabled, null,
                $"builtin:{BuiltinKey(manifest)}"));
        }

        ScanDirectory(ctx.ActivePluginsDir, ctx.Engine, isEnabled: true, byKey);
        ScanDirectory(ctx.DisabledPluginsDir, ctx.Engine, isEnabled: false, byKey);

        return byKey.Values
            .Where(item => includeIncompatible || item.IsCompatible)
            .OrderBy(item => item.Manifest.LoadOrder)
            .ThenBy(item => item.Manifest.Id, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Manifest.Engine.ToString(), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Dedupe key for a built-in manifest; engines may ship the same logical id.</summary>
    public static string BuiltinKey(PluginManifest manifest) => $"{manifest.Id}@{manifest.Engine}";

    public static bool IsCompatible(PluginManifest manifest, EEngineKind projectEngine)
        => manifest.Engine == EEngineKind.Any || manifest.Engine == projectEngine;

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
        PluginConfig.ValidateManifest(manifest);
        return manifest;
    }

    /// <summary>Loads every embedded official manifest, ordered by resource name for deterministic output.</summary>
    public static IReadOnlyList<PluginManifest> LoadBuiltinManifests()
    {
        var asm = typeof(PluginCatalog).Assembly;
        var list = new List<PluginManifest>();

        foreach (string resName in asm.GetManifestResourceNames()
                     // Logical names keep the directory hierarchy (for example
                     // "ObFramework.Cli.BuiltinManifests.Unity\\UI\\manifest.json"), so match the
                     // prefix instead of a dotted suffix; deploy-manifest.json must stay excluded.
                     .Where(name => name.StartsWith(BuiltinManifestsResourcePrefix, StringComparison.Ordinal) &&
                                    name.EndsWith(ManifestFileName, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(name => name, StringComparer.Ordinal))
        {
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
        Dictionary<string, PluginItem> byKey)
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
            AddChecked(byKey, manifest.Id, CreateItem(manifest, projectEngine, isBuiltin: false, isEnabled, dir, manifestPath));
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
        bool compatible = IsCompatible(manifest, projectEngine);
        return new PluginItem(manifest, isBuiltin, isEnabled, compatible, dirPath, sourceLabel);
    }

    private static void AddChecked(Dictionary<string, PluginItem> byKey, string key, PluginItem item)
    {
        if (byKey.TryGetValue(key, out var existing))
            throw new InvalidOperationException($"Duplicate plugin id '{key}': '{existing.SourceLabel}' and '{item.SourceLabel}'.");

        byKey.Add(key, item);
    }
}
