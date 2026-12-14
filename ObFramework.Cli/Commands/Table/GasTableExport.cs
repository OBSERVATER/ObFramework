using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ObFramework.Cli.Commands.Config;
using ObFramework.Plugins.Core.GAS.Attributes.Core;
using ObFramework.Plugins.Core.GAS.Config;
using ObFramework.Plugins.Core.GAS.GameplayEffect;

namespace ObFramework.Cli.Commands.Table;

internal static class GasTableExport
{
    internal static async Task<int> RunAsync(string dll, string root, string conf, string codeDir,
        string dataDir, bool code, bool data, Func<Task<int>>? runPrimary, string? registrationAssembly, CancellationToken ct)
    {
        var scratch = Directory.CreateTempSubdirectory("ob-gas-");
        try
        {
            var exit = await LubanRunner.StartAsync(dll, root, ct, "--conf", conf, "-t", "client", "--strict",
                "-d", "json", "-x", "outputDataDir=" + scratch.FullName);
            if (exit != 0) return exit;
            ct.ThrowIfCancellationRequested();
            using var registration = registrationAssembly == null ? null : new GasRegistrarAssembly(registrationAssembly);
            var files = Prepare(scratch.FullName, codeDir, dataDir, code, data, registration?.CreateRegistrar());
            if (runPrimary != null)
            {
                exit = await runPrimary();
                if (exit != 0) return exit;
            }
            ct.ThrowIfCancellationRequested();
            foreach (var file in files) Write(file.Directory, file.Name, file.Content);
            return 0;
        }
        finally { scratch.Delete(true); }
    }

    internal sealed record Output(string Directory, string Name, string Content);

    internal static List<Output> Prepare(string source, string codeDir, string dataDir, bool code, bool data,
        IGASConfigRegistrar? registrar = null)
    {
        var attributeRows = ReadRows(source, "attributes", "Attribute.xlsx/Attributes");
        var effectRows = ReadRows(source, "effects", "Effect.xlsx/Effects");
        var componentRows = ReadRows(source, "components", "Effect.xlsx/Components");
        var abilityRows = ReadRows(source, "abilities", "Ability.xlsx/Abilities");
        var locations = new Dictionary<(GASConfigTable Table, int Id, int? Index), GasRow>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var fields = new StringBuilder();
        var members = new List<string>();
        var library = new GASConfigLibrary();
        foreach (var row in attributeRows)
        {
            var key = row.GetString("key");
            if (!Regex.IsMatch(key, @"\A[A-Za-z_][A-Za-z0-9_]*\z") || key is "All" or "CombatAttributes" || !keys.Add(key))
                throw row.Error("key", $"Invalid or duplicate key '{key}'.");
            library.RegisterAttribute(new AttributeKey<float>(key));
            if (code)
            {
                var comment = System.Security.SecurityElement.Escape(row.GetString("comment"))!;
                foreach (var line in comment.ReplaceLineEndings("\n").Split('\n'))
                    fields.AppendLine("    /// " + line);
                fields.AppendLine($"    public static readonly AttributeKey<float> @{key} = new AttributeKey<float>(\"{key}\");");
                members.Add("@" + key);
            }
        }
        registrar?.Register(library);

        var effects = new Dictionary<int, EffectConfig>();
        var parts = new Dictionary<int, List<JObject>>();
        foreach (var row in effectRows)
        {
            var id = row.Get<int>("id");
            if (!Enum.TryParse<EEffectDurationType>(row.GetString("durationType"), out var duration) || !Enum.IsDefined(duration))
                throw row.Error("durationType", $"Invalid duration type '{row.GetString("durationType")}'.", $"id={id}");
            var effect = new EffectConfig { Id = id, Name = row.GetString("name"), DurationType = duration,
                DurationTicks = row.Get<int>("durationTicks"), PeriodTicks = row.Get<int>("periodTicks") };
            if (id <= 0 || !effects.TryAdd(id, effect))
                throw row.Error("id", "Invalid or duplicate ID.", $"id={id}");
            locations.Add((GASConfigTable.Effect, id, null), row);
            parts.Add(id, new List<JObject>());
        }
        foreach (var row in componentRows)
        {
            var id = row.Get<int>("effectId");
            if (!parts.TryGetValue(id, out var list))
                throw row.Error("effectId", $"Unknown effect ID {id}.", $"effectId={id}");
            var component = new JObject();
            foreach (var column in row.Data.Properties())
            {
                if (column.Name == "effectId")
                    continue;
                var field = char.ToUpperInvariant(column.Name[0]) + column.Name[1..];
                if (component.ContainsKey(field))
                    throw row.Error(column.Name, "Duplicate component field.", $"effectId={id}");
                component.Add(field, column.Value);
            }
            locations.Add((GASConfigTable.Component, id, list.Count), row);
            list.Add(component);
        }
        foreach (var effect in effects.Values) effect.Components = parts[effect.Id].ToArray();
        var abilities = new Dictionary<int, AbilityConfig>();
        foreach (var row in abilityRows)
        {
            var id = row.Get<int>("id");
            int cost = row.Get<int>("commitEffectId");
            int effectId = row.Get<int>("effectId");
            var ability = new AbilityConfig { Id = id, Name = row.GetString("name"),
                Behavior = "ApplyEffect", Parameters = new JObject { ["EffectId"] = effectId }, CommitEffectId = cost == 0 ? null : cost };
            if (id <= 0 || !abilities.TryAdd(id, ability))
                throw row.Error("id", "Invalid or duplicate ID.", $"id={id}");
            locations.Add((GASConfigTable.Ability, id, null), row);
        }

        try { library.Load(effects.Values, abilities.Values); }
        catch (GASConfigException ex) when (locations.TryGetValue((ex.Table, ex.Id, ex.ComponentIndex), out var row))
        {
            var field = row.Data.Property(ex.Field, StringComparison.OrdinalIgnoreCase)?.Name ?? ex.Field;
            throw row.Error(field, ex.Reason, $"{(ex.Table == GASConfigTable.Component ? "effectId" : "id")}={ex.Id}");
        }
        catch (GASConfigException ex)
        {
            throw new SetupConfigException(ex.Message, ex);
        }

        var files = new List<Output>();
        if (code)
        {
            var attributeCode = "// <auto-generated/>\nusing ObFramework.Integrated.GAS.Attributes.Core;\n\n" +
                "public static class CombatAttributes\n{\n" + fields +
                "    public static readonly AttributeKey<float>[] All = { " + string.Join(", ", members) + " };\n}\n";
            files.Add(new(codeDir, "CombatAttributes.cs", attributeCode));
            using var stream = typeof(GasTableExport).Assembly.GetManifestResourceStream("GasStarter/GasConfigCatalog.txt")!;
            using var reader = new StreamReader(stream);
            files.Add(new(codeDir, "GasConfigCatalog.cs", reader.ReadToEnd()));
        }
        if (data)
        {
            files.Add(new(dataDir, "GasEffects.json", JsonConvert.SerializeObject(effects.Values, Formatting.Indented)));
            files.Add(new(dataDir, "GasAbilities.json", JsonConvert.SerializeObject(abilities.Values, Formatting.Indented)));
        }
        return files;
    }

    private static GasRow[] ReadRows(string source, string file, string table)
    {
        try
        {
            var rows = JArray.Parse(File.ReadAllText(Path.Combine(source, file + ".json")));
            return rows.Select((row, index) => new GasRow(table, index + 1, (JObject)row)).ToArray();
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidCastException)
        {
            throw new SetupConfigException($"Cannot read {table}: {ex.Message}", ex);
        }
    }

    private sealed record GasRow(string Table, int Number, JObject Data)
    {
        internal T Get<T>(string field)
        {
            try { return (Data[field] ?? throw Error(field, "Missing value.")).ToObject<T>()!; }
            catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException or OverflowException)
            {
                throw Error(field, ex.Message);
            }
        }

        internal string GetString(string field) => Data[field] is { Type: not JTokenType.Null }
            ? Get<string>(field) : "";

        internal SetupConfigException Error(string field, string reason, string? id = null) =>
            new($"{Table} row {Number}{(id == null ? "" : " " + id)} field={field}: {reason}");
    }

    private static void Write(string directory, string name, string content)
    {
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, name);
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, content);
            File.Move(temp, target, true);
        }
        finally { File.Delete(temp); }
    }
}
