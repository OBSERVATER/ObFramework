using System.ComponentModel;
using System.Diagnostics;
using ObFramework.Cli.Commands.Init;
using ObFramework.Cli.Deployment;
using ObFramework.Cli.Unity;
using ObFramework.Utility.Enums;
using Newtonsoft.Json;
using ObFramework.Editor.Status;
using ObFramework.Plugins.Communication;
using ObFramework.Plugins.Communication.Editor;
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

    private sealed record Probe(int Code, StatusReply? Reply = null);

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
            var directory = EditorInstance.DirectoryPath(root);
            if (!Directory.Exists(directory)) return Error(2, "not_running");
            if (IsLink(directory) || IsLink(Path.GetDirectoryName(directory)!)) return Error(4, "invalid_instance");

            var files = Directory.EnumerateFiles(directory, "*.json")
                .Where(path => settings.Session == null ||
                    Path.GetFileNameWithoutExtension(path).Equals(settings.Session, StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.Ordinal);
            var project = EditorInstance.ProjectId(root);
            var results = await Task.WhenAll(files.Select(path => ReadStatus(path, project, cancellationToken)));
            var live = results.Where(x => x.Reply != null).Select(x => x.Reply!).ToArray();
            if (live.Length > 1)
                return Error(3, "multiple_instances", live.Select(x => x.Session).ToArray());
            if (live.Length == 0)
            {
                if (results.Any(x => x.Code == 4)) return Error(4, "invalid_instance");
                if (results.Any(x => x.Code == 5)) return Error(5, "unreachable");
                return Error(2, "not_running");
            }

            var status = live[0];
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

    private static bool IsLink(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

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

    private static async Task<Probe> ReadStatus(string path, string project, CancellationToken ct)
    {
        EditorInstance instance;
        try
        {
            if (IsLink(path) || new FileInfo(path).Length > 16384) return new Probe(4);
            var text = await File.ReadAllTextAsync(path, ct);
            var record = JsonConvert.DeserializeObject<EditorInstance>(text);
            if (record == null || record.Project != project || record.Version != EditorInstance.ProtocolVersion ||
                record.Engine is not ("unity" or "godot") || record.Port is < 1 or > 65535 || record.Pid <= 0 ||
                !Guid.TryParseExact(record.Session, "N", out _) || Path.GetFileName(path) != record.Session + ".json" ||
                record.Secret?.Length != 44 || !Convert.TryFromBase64String(record.Secret, new byte[32], out var size) || size != 32)
                return new Probe(4);
            instance = record;

            // A slow editor can still own its record. Only prune a validated session with a dead process.
            if (!IsRunning(instance.Pid))
            {
                if (await File.ReadAllTextAsync(path, ct) == text) File.Delete(path);
                return new Probe(2);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (FileNotFoundException) { return new Probe(2); }
        catch (DirectoryNotFoundException) { return new Probe(2); }
        catch (Exception) { return new Probe(4); }

        try
        {
            using var connection = new CommunicationConnection(instance.Port, TimeSpan.FromSeconds(2));
            var request = instance.CreateRequest();
            var response = await new EditorClient(connection).Status(request, ct);
            if (!instance.Verify(request, response)) return new Probe(4);
            return new Probe(0, response);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // A remote exception or a malformed peer must never leak into CLI output.
            return new Probe(5);
        }
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return true; }
    }
}
