using System.ComponentModel;
using ObFramework.Core;
using ObFramework.Core.Plugins.Ini;
using ObFramework.Utility.Enums;
using Spectre.Console;
using Spectre.Console.Cli;

namespace ObFramework.Cli.Commands.Plugin;

public sealed class PluginCommandSettings : CommandSettings
{
    [CommandArgument(0, "[action]")]
    [Description("Action: list, add, remove, enable, disable, sync, generate, config")]
    public string Action { get; init; } = "list";

    [CommandArgument(1, "[target]")]
    [Description("Plugin id (enable/disable/remove) or source path (add) or list/get/set/reset (config)")]
    public string? Target { get; init; }

    [CommandArgument(2, "[arguments]")]
    [Description("config list [id], get <id> <key>, set <id> <key> <value>, reset <id> [key]")]
    public string[] Arguments { get; init; } = Array.Empty<string>();

    [CommandOption("--disabled")]
    [Description("Install external plugin in disabled state (add only)")]
    public bool Disabled { get; init; }

    [CommandOption("--project <PATH>")]
    [Description("Explicit project root or setup.json path")]
    public string? Project { get; init; }

    [CommandOption("--target <PURPOSE>")]
    [Description("Generation purpose: development (default) or distribution")]
    public string? Purpose { get; init; }

    [CommandOption("--output <DIRECTORY>")]
    [Description("Separate output directory for distribution generation")]
    public string? Output { get; init; }

    [CommandOption("--all")]
    [Description("Include plugins for other engines (list only)")]
    public bool All { get; init; }
}

public sealed class PluginCommand : Command<PluginCommandSettings>
{
    public override int Execute(CommandContext context, PluginCommandSettings settings,CancellationToken ct)
    {
        var ctx = PluginContext.Resolve(settings.Project);

        if (settings.Arguments.Length != 0 && !settings.Action.Equals("config", StringComparison.OrdinalIgnoreCase))
            return Fail("Unexpected plugin arguments.");

        if (settings.Action.Equals("generate", StringComparison.OrdinalIgnoreCase))
        {
            if (settings.Target != null || settings.Disabled || settings.All)
                return Fail("Unexpected plugin generation arguments.");
            switch (settings.Purpose?.ToLowerInvariant() ?? "development")
            {
                case "development" when settings.Output == null:
                    return RunSync(ctx);
                case "distribution" when !string.IsNullOrWhiteSpace(settings.Output):
                    PluginGenerator.GenerateDistribution(ctx, settings.Output);
                    AnsiConsole.MarkupLine($"[green]Generated distribution plugins in {Markup.Escape(settings.Output)}[/]");
                    return 0;
                default:
                    return Fail("Use plugin generate --target development or plugin generate --target distribution --output <directory>.");
            }
        }
        if (settings.Purpose != null || settings.Output != null)
            return Fail("Only 'plugin generate' accepts --target and --output.");

        return settings.Action.ToLowerInvariant() switch
        {
            "list" => RunList(ctx, settings.All),
            "enable" => Toggle(ctx, settings.Target, enable: true),
            "disable" => Toggle(ctx, settings.Target, enable: false),
            "config" => PluginConfig.Run(ctx, settings.Target, settings.Arguments),
            "sync" => RunSync(ctx),
            "add" => RunAdd(ctx, settings.Target, settings.Disabled),
            "remove" => RunRemove(ctx, settings.Target),
            _ => Fail($"Unknown action '{settings.Action}'. Use: list, add, remove, enable, disable, sync, generate, config.")
        };
    }

    private static int RunList(PluginContext ctx, bool includeAll)
    {
        var items = PluginCatalog.Scan(ctx, includeIncompatible: includeAll);

        var table = new Spectre.Console.Table()
            .AddColumn("Id")
            .AddColumn("Origin")
            .AddColumn("Payload")
            .AddColumn("Engine")
            .AddColumn("Required")
            .AddColumn("Status")
            .AddColumn("Dependencies");

        foreach (var item in items)
        {
            string status = !item.IsCompatible
                ? "[yellow]Incompatible[/]"
                : item.IsEnabled ? "[green]Enabled[/]" : "[grey]Disabled[/]";

            string deps = item.Manifest.Dependencies.Length == 0
                ? "-"
                : string.Join(", ", item.Manifest.Dependencies);

            table.AddRow(
                item.Manifest.Id,
                item.IsBuiltin ? "Builtin" : "External",
                item.Manifest.PayloadType.ToString(),
                item.Manifest.Engine.ToString(),
                item.Manifest.Required.ToString(),
                status,
                deps);
        }

        AnsiConsole.Write(table);
        return 0;
    }

    // Internal so tests can assert the Required/manifest guards without a Spectre command host.
    internal static int Toggle(PluginContext ctx, string? pluginId, bool enable)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
            return Fail($"Plugin id is required for '{(enable ? "enable" : "disable")}'.");

        var items = PluginCatalog.Scan(ctx, includeIncompatible: false);
        var target = items.FirstOrDefault(x =>
            string.Equals(x.Manifest.Id, pluginId, StringComparison.OrdinalIgnoreCase));

        if (target == null)
            return Fail($"Plugin '{pluginId}' not found for engine '{ctx.Engine}'.");

        if (!enable && target.Manifest.Required != PluginRequirement.Optional)
            return Fail($"Cannot disable '{target.Manifest.Id}': it is required ({target.Manifest.Required}).");

        if (target.IsEnabled == enable)
            return RunSync(ctx);

        if (!enable)
        {
            var dependents = PluginGraph.FindEnabledDependents(items, target.Manifest.Id);
            if (dependents.Count > 0)
                return Fail($"Cannot disable '{target.Manifest.Id}': required by [{string.Join(", ", dependents)}].");
        }
        else
        {
            var enabledIds = items.Where(x => x.IsEnabled)
                .Select(x => x.Manifest.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var missing = target.Manifest.Dependencies
                .Select(d => d.Trim())
                .Where(d => !enabledIds.Contains(d))
                .ToList();

            if (missing.Count > 0)
                return Fail($"Cannot enable '{target.Manifest.Id}': enable dependencies first [{string.Join(", ", missing)}].");
        }

        PluginConfig.ValidateExisting(ctx, items);
        PluginGraph.SortEnabled(items.Select(item => item == target ? item with { IsEnabled = enable } : item).ToList());
        if (target.IsBuiltin)
        {
            ctx.SetBuiltinEnabled(target.Manifest.Id, enable);
        }
        else
        {
            if (enable && target.Manifest.PayloadType == EPayloadType.DLL)
                PluginDllValidator.ValidateInDirectory(target.DirectoryPath!, target.Manifest);

            string destRoot = enable ? ctx.ActivePluginsDir : ctx.DisabledPluginsDir;
            MoveDirectory(target.DirectoryPath!, destRoot, syncUnityMeta: ctx.Engine == EEngineKind.Unity);
        }

        return RunSync(ctx);
    }

    internal static int RunSync(PluginContext ctx)
    {
        var items = PluginCatalog.Scan(ctx, includeIncompatible: false);
        var orderedEnabled = PluginGraph.SortEnabled(items);

        PluginGenerator.GenerateAll(ctx, items, orderedEnabled);
        AnsiConsole.MarkupLine(
            $"[green]Synced {orderedEnabled.Count} enabled plugins -> {Markup.Escape(ctx.PluginsIniPath)}[/]");
        return 0;
    }
    private static int RunAdd(PluginContext ctx, string? sourcePath, bool installDisabled)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            return Fail("Source directory or .zip path is required for 'add'.");

        var manifest = PluginInstaller.Add(ctx, sourcePath, installDisabled);
        string stateLabel = installDisabled ? "disabled" : "enabled";
        AnsiConsole.MarkupLine($"[green]Added plugin '{Markup.Escape(manifest.Id)}' ({stateLabel}) and synced artifacts.[/]");
        return 0;
    }

    private static int RunRemove(PluginContext ctx, string? pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
            return Fail("Plugin id is required for 'remove'.");

        PluginInstaller.Remove(ctx, pluginId);
        AnsiConsole.MarkupLine($"[green]Removed plugin '{Markup.Escape(pluginId)}' and synced artifacts.[/]");
        return 0;
    }
    private static void MoveDirectory(string sourceDir, string destRoot, bool syncUnityMeta)
    {
        string trimmed = Path.TrimEndingDirectorySeparator(sourceDir);
        string destDir = Path.Combine(destRoot, Path.GetFileName(trimmed));

        Directory.CreateDirectory(destRoot);
        if (Directory.Exists(destDir))
            throw new IOException($"Target directory already exists: {destDir}");

        string sourceMeta = trimmed + ".meta";
        string destMeta = destDir + ".meta";
        bool hasMeta = syncUnityMeta && File.Exists(sourceMeta);

        Directory.Move(trimmed, destDir);
        if (!hasMeta)
            return;

        try
        {
            if (File.Exists(destMeta))
                File.Delete(destMeta);
            File.Move(sourceMeta, destMeta);
        }
        catch
        {
            if (Directory.Exists(destDir) && !Directory.Exists(trimmed))
                Directory.Move(destDir, trimmed);
            throw;
        }
    }

    private static int Fail(string message)
    {
        AnsiConsole.MarkupLine($"[red]{Markup.Escape(message)}[/]");
        return 1;
    }
}
