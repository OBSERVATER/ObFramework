using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ObFramework.Cli.Commands.Proto;

internal static class ProtoOutput
{
    private const string Marker = ".ob-proto.json";
    private sealed record Ownership(bool Builtin, SortedDictionary<string, string> Files);

    internal static bool Publish(string output, IReadOnlyDictionary<string, string> files, bool builtin, CancellationToken ct)
    {
        var contents = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, source) in files)
        {
            var path = name.Replace('\\', '/');
            if (Path.IsPathRooted(path) || !path.EndsWith(".g.cs", StringComparison.Ordinal) ||
                path.Split('/').Any(s => s is "" or "." or ".." || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ||
                !names.Add(path))
                throw new InvalidOperationException($"Invalid or duplicate generated filename '{name}'.");
            contents.Add(path, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))));
        }
        var stamp = JsonSerializer.Serialize(new Ownership(builtin, contents));
        if (Directory.Exists(output))
        {
            if (File.GetAttributes(output).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Generated output cannot be a linked directory.");
            if (Directory.EnumerateFileSystemEntries(output).Any())
            {
                var marker = Path.Combine(output, Marker);
                if (!File.Exists(marker)) throw new IOException($"Output directory is not owned by ob proto: {output}");
                var original = File.ReadAllText(marker);
                var previous = JsonSerializer.Deserialize<Ownership>(original);
                if (previous?.Files == null || previous.Builtin != builtin)
                    throw new IOException("Use separate output directories for user and bundled protocols.");
                Verify(output, output, previous.Files);
                if (previous.Files.Count != 0)
                    throw new IOException("Generated files are missing. Use a new output directory.");
                if (original == stamp) return false;
            }
        }

        var stage = output + ".stage-" + Guid.NewGuid().ToString("N");
        var backup = output + ".old-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try
        {
            foreach (var (name, source) in files)
            {
                ct.ThrowIfCancellationRequested();
                var path = Path.Combine(stage, name.Replace('\\', '/'));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, source);
            }
            File.WriteAllText(Path.Combine(stage, Marker), stamp);
            ct.ThrowIfCancellationRequested();
            if (Directory.Exists(output)) Directory.Move(output, backup);
            try { Directory.Move(stage, output); }
            catch
            {
                if (Directory.Exists(backup)) Directory.Move(backup, output);
                throw;
            }
            if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true);
            return true;
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        }
    }

    private static void Verify(string root, string folder, SortedDictionary<string, string> remaining)
    {
        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"Refusing to replace linked output '{entry.FullName}'.");
            if (entry is DirectoryInfo directory)
            {
                if (!directory.EnumerateFileSystemInfos().Any())
                    throw new IOException($"Refusing to remove unowned directory '{directory.FullName}'.");
                Verify(root, entry.FullName, remaining);
                continue;
            }
            var relative = Path.GetRelativePath(root, entry.FullName).Replace('\\', '/');
            if (relative == Marker) continue;
            using var stream = File.OpenRead(entry.FullName);
            if (!relative.EndsWith(".g.cs", StringComparison.Ordinal) || !remaining.Remove(relative, out var hash) ||
                hash != Convert.ToHexString(SHA256.HashData(stream)))
                throw new IOException($"Refusing to replace modified or unowned file '{entry.FullName}'.");
        }
    }
}
