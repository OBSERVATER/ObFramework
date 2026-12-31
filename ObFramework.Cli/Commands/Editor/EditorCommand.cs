using System.ComponentModel;
using ObFramework.Cli.Commands.Init;
using ObFramework.Cli.Deployment;
using ObFramework.Cli.Unity;
using ObFramework.Utility.Enums;
using Newtonsoft.Json;
using Spectre.Console.Cli;

namespace ObFramework.Cli.Commands.Editor;

internal sealed class EditorCommand : AsyncCommand<EditorCommand.Settings>
{
    internal sealed class Settings : CommandSettings
    {
        [Description("status (live IPC), list, install, update or uninstall.")]
        [CommandArgument(0, "<action>")] public string Action { get; init; } = "";
        [CommandOption("--project <PATH>")] public string? Project { get; init; }
        [CommandOption("--session <ID>")] public string? Session { get; init; }
        [Description("Local release ZIP or directory containing versioned ZIP files.")]
        [CommandOption("--source <PATH>")] public string? Source { get; init; }
        [Description("Exact editor package version.")]
        [CommandOption("--version <VERSION>")] public string? Version { get; init; }
        [CommandOption("--json")] public bool Json { get; init; }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        int Error(int code, string error, string[]? sessions = null)
        {
            if (settings.Json)
                Console.WriteLine(JsonConvert.SerializeObject(new { ok = false, error, sessions },
                    new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }));
            else
                Console.Error.WriteLine(sessions == null ? error : $"{error}. Use --session with one of {string.Join(", ", sessions)}");
            return code;
        }

        try
        {
            if (settings.Action is "install" or "update" or "list" or "uninstall")
            {
                if (settings.Session != null ||
                    settings.Action is "list" or "uninstall" && (settings.Source != null || settings.Version != null))
                    return Error(1, "invalid_arguments");
                var projectRoot = ResolveProject(settings.Project);
                if (projectRoot == null) return Error(1, "invalid_arguments");
                cancellationToken.ThrowIfCancellationRequested();
                var engine = EngineProject.Resolve(null, projectRoot);
                if (engine == EEngineKind.Unity && settings.Action != "list")
                    UnityProject.RequireClosed(projectRoot);
                var message = EditorPackageInstaller.Run(projectRoot, engine, settings.Action, settings.Version, settings.Source);
                Console.WriteLine(settings.Json
                    ? JsonConvert.SerializeObject(new { ok = true, engine = engine.ToString(), message })
                    : message);
                return 0;
            }
            if (settings.Action != "status" || settings.Source != null || settings.Version != null ||
                settings.Session != null && !Guid.TryParseExact(settings.Session, "N", out _))
                return Error(1, "invalid_arguments");
            var root = ResolveProject(settings.Project);
            if (root == null) return Error(1, "invalid_arguments");
            var discovery = await EditorDiscovery.FindLiveAsync(root, settings.Session, cancellationToken);
            if (discovery.Status is not { } status)
                return Error(discovery.ExitCode, discovery.ErrorCode, discovery.Sessions);
            Console.WriteLine(settings.Json
                ? JsonConvert.SerializeObject(new { ok = true, engine = status.Engine, state = status.State, session = status.Session })
                : $"{status.Engine} {status.State} ({status.Session})");
            return 0;
        }
        catch (OperationCanceledException) { return Error(1, "cancelled"); }
        catch (Exception ex) when (settings.Action != "status") { return Error(1, ex.Message); }
        catch (ArgumentException) { return Error(1, "invalid_arguments"); }
        catch (Exception) { return Error(4, "invalid_instance"); }
    }

    private static string? ResolveProject(string? project)
    {
        project ??= Environment.GetEnvironmentVariable("OB_PROJECT_ROOT");
        if (!string.IsNullOrWhiteSpace(project))
        {
            var path = Path.GetFullPath(project);
            if (Directory.Exists(path)) return path;
            return File.Exists(path) && Path.GetFileName(path).Equals("setup.json", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(path) : null;
        }

        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "setup.json")) ||
                File.Exists(Path.Combine(dir.FullName, "project.godot")) ||
                File.Exists(Path.Combine(dir.FullName, "ProjectSettings", "ProjectVersion.txt")))
                return dir.FullName;
        return Directory.GetCurrentDirectory();
    }
}
