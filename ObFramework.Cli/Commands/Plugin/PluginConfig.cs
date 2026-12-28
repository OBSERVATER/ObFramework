using System.Globalization;
using ObFramework.Core.Plugins.Ini;

namespace ObFramework.Cli.Commands.Plugin;

internal static class PluginConfig
{
    internal sealed record Edit(string Id, IReadOnlyDictionary<string, string> Values);

    internal static PluginIniRuntime? Read(PluginContext ctx) =>
        File.Exists(ctx.PluginsIniPath) ? new PluginIniRuntime(File.ReadAllText(ctx.PluginsIniPath)) : null;

    internal static int Run(PluginContext ctx, string? action, string[] args)
    {
        var verb = action?.ToLowerInvariant() ?? "list";
        if ((verb, args.Length) is not (("list", 0 or 1) or ("get", 2) or ("set", 3) or ("reset", 1 or 2)))
            throw new ArgumentException("Use plugin config list [id], get <id> <key>, set <id> <key> <value> or reset <id> [key].");

        var items = PluginCatalog.Scan(ctx);
        var targets = items.Where(x => args.Length == 0 ||
            x.Manifest.Id.Equals(args[0], StringComparison.OrdinalIgnoreCase)).ToArray();
        if (targets.Length == 0)
            throw new ArgumentException($"Plugin '{args.FirstOrDefault()}' not found for engine '{ctx.Engine}'.");

        var manifest = targets[0].Manifest;
        var key = args.Length < 2 ? null : manifest.DefaultConfigs.Keys.FirstOrDefault(
            k => k.Equals(args[1], StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown setting '{args[1]}' for '{manifest.Id}'.");

        if (verb is "list" or "get")
        {
            var ini = Read(ctx);
            foreach (var target in targets)
            {
                var m = target.Manifest;
                if (m.DefaultConfigs.Count == 0)
                    Console.WriteLine($"{m.Id}: no declared settings");
                foreach (var (name, fallback) in m.DefaultConfigs)
                {
                    if (key != null && key != name) continue;
                    var value = ini?.GetConfig(m.Id).GetValueOrDefault(name) ?? fallback;
                    var rule = m.ConfigRules.GetValueOrDefault(name, "text");
                    Console.WriteLine($"{m.Id} {name}={value} (default={fallback}, rule={rule})");
                }
            }
            return 0;
        }

        if (manifest.DefaultConfigs.Count == 0)
            throw new ArgumentException($"Plugin '{manifest.Id}' has no declared settings.");
        var values = key == null ? manifest.DefaultConfigs : new Dictionary<string, string>
        {
            [key] = verb == "set" ? args[2] : manifest.DefaultConfigs[key]
        };
        PluginGenerator.GenerateAll(ctx, items, PluginGraph.SortEnabled(items), new Edit(manifest.Id, values));
        Console.WriteLine($"Updated {manifest.Id} in {ctx.PluginsIniPath}");
        return 0;
    }

    internal static void ValidateManifest(PluginManifest manifest)
    {
        manifest.ConfigRules ??= new(StringComparer.OrdinalIgnoreCase);
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in manifest.DefaultConfigs)
            if (!keys.Add(key) || key.Length == 0 || key.Trim() != key ||
                key.IndexOfAny(['=', '\r', '\n']) >= 0 || value == null || value.IndexOfAny(['\r', '\n']) >= 0)
                throw new FormatException($"Invalid or duplicate default setting '{manifest.Id}.{key}'.");

        foreach (var key in manifest.ConfigRules.Keys)
            if (!keys.Contains(key))
                throw new FormatException($"Missing default for '{manifest.Id}.{key}'.");

        Validate(manifest, new Dictionary<string, string>(manifest.DefaultConfigs, StringComparer.OrdinalIgnoreCase));
    }

    // Check before changing disabledBuiltins or moving/removing an external plugin.
    internal static void ValidateExisting(PluginContext ctx, IEnumerable<PluginItem> items)
    {
        var ini = Read(ctx);
        if (ini == null) return;
        foreach (var item in items)
            Validate(item.Manifest, ini.GetConfig(item.Manifest.Id));
    }

    internal static void Validate(PluginManifest manifest, IReadOnlyDictionary<string, string> values)
    {
        foreach (var (key, rule) in manifest.ConfigRules)
        {
            if (!values.TryGetValue(key, out var raw)) continue;
            var value = raw.Trim();
            var valid = rule switch
            {
                "positive-int" => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0,
                "positive-float" => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)
                    && float.IsFinite(f) && f > 0,
                "auto-or-int" => value.Equals("Auto", StringComparison.OrdinalIgnoreCase) ||
                    int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
                "path" => value.Length > 0 && value.IndexOfAny(Path.GetInvalidPathChars()) < 0,
                not null when rule.StartsWith("one-of:", StringComparison.Ordinal) =>
                    rule[7..].Split('|').Contains(value, StringComparer.OrdinalIgnoreCase),
                _ => throw new FormatException($"Unknown rule '{rule}' for '{manifest.Id}.{key}'.")
            };
            if (!valid || raw.Contains('\0'))
                throw new FormatException($"Invalid value '{raw}' for '{manifest.Id}.{key}'. Expected {rule}.");
        }
    }
}
