using System.Diagnostics;
using Newtonsoft.Json;
using ObFramework.Editor.Status;
using ObFramework.Plugins.Communication;
using ObFramework.Plugins.Communication.Editor;

namespace ObFramework.Cli.Commands.Editor;

internal static class EditorDiscovery
{
    internal sealed record DiscoveryResult(
        int ExitCode,
        string ErrorCode,
        EditorInstance? Instance = null,
        string[]? Sessions = null,
        StatusReply? Status = null);

    private sealed record Probe(int Code, EditorInstance? Instance = null, StatusReply? Reply = null);

    internal static async Task<DiscoveryResult> FindLiveAsync(
        string root, string? session, CancellationToken cancellationToken)
    {
        var directory = EditorInstance.DirectoryPath(root);
        if (!Directory.Exists(directory))
            return new DiscoveryResult(2, "not_running");
        if (IsLink(directory) || IsLink(Path.GetDirectoryName(directory)!))
            return new DiscoveryResult(4, "invalid_instance");

        var files = Directory.EnumerateFiles(directory, "*.json")
            .Where(path => session == null ||
                Path.GetFileNameWithoutExtension(path).Equals(session, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal);
        var project = EditorInstance.ProjectId(root);
        var results = await Task.WhenAll(files.Select(path => ProbeAsync(path, project, cancellationToken)));
        var live = results.Where(x => x.Reply != null && x.Instance != null).ToArray();
        if (live.Length > 1)
            return new DiscoveryResult(3, "multiple_instances", Sessions: live.Select(x => x.Reply!.Session).ToArray());
        if (live.Length == 0)
        {
            if (results.Any(x => x.Code == 4)) return new DiscoveryResult(4, "invalid_instance");
            if (results.Any(x => x.Code == 5)) return new DiscoveryResult(5, "unreachable");
            return new DiscoveryResult(2, "not_running");
        }

        return new DiscoveryResult(0, string.Empty, live[0].Instance, Status: live[0].Reply);
    }

    private static bool IsLink(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    private static async Task<Probe> ProbeAsync(string path, string project, CancellationToken ct)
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
            return new Probe(0, instance, response);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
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
