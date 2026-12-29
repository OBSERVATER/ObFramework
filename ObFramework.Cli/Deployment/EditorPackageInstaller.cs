using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using NuGet.Versioning;
using ObFramework.Cli.Unity;
using ObFramework.Utility.Enums;

namespace ObFramework.Cli.Deployment;

/// <summary>Installs a pinned project-relative editor release, independently of runtime deployment.</summary>
internal static class EditorPackageInstaller
{
    private const string Upm = "Packages/com.obframework.editor/";
    private const string Addon = "addons/obf/";
    private const string Example = "obf-ui.example.json";
    private const string LegacyEditor = "Assets/ObFramework/Editor/";
    private const string LegacyPlan = "Assets/ObFramework/obf-deploy.json";
    private const string Header = "// ObFramework Godot deployment SHA256 ";
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private sealed record Receipt(string Engine, string Version, Dictionary<string, string> Files);

    internal static string Run(string root, EEngineKind engine, string action, string? version = null,
        string? source = null, bool? status = null)
    {
        if (engine is not (EEngineKind.Unity or EEngineKind.Godot) ||
            action is not ("init" or "install" or "update" or "list" or "uninstall"))
            throw new DeploymentException("Unsupported editor or action.");

        root = Path.GetFullPath(root);
        bool unity = engine == EEngineKind.Unity;
        string prefix = unity ? Upm : Addon;
        string record = $".obf/editor-{engine}.json";
        string receiptPath = SafePath(root, record);
        Receipt? old = null;
        if (File.Exists(receiptPath))
        {
            old = JsonSerializer.Deserialize<Receipt>(File.ReadAllBytes(receiptPath));
            if (old?.Engine != engine.ToString() || old.Files == null || !NuGetVersion.TryParse(old.Version, out _))
                throw new DeploymentException($"Invalid editor receipt: {receiptPath}");
            foreach (string name in old.Files.Keys) ValidateName(name, prefix);
        }

        var owned = old == null ? new Dictionary<string, string>(Paths) : new(old.Files, Paths);
        bool Changed(string name)
        {
            string path = SafePath(root, name);
            return File.Exists(path) && DeploymentHash.ComputeSha256(File.ReadAllBytes(path)) != owned[name];
        }
        if (action == "list")
        {
            if (old == null) return $"{engine} editor: unmanaged or not installed.";
            var differences = owned.Keys.Where(k => !File.Exists(SafePath(root, k)) || Changed(k)).ToArray();
            return $"{engine} editor {old.Version}: " +
                (differences.Length == 0 ? "installed." : "modified or missing: " + string.Join(", ", differences));
        }
        if (action == "update" && old == null) throw new DeploymentException("Run ob editor install first.");
        var changes = new Dictionary<string, byte[]?>(Paths);
        if (action == "uninstall")
        {
            if (old == null) return $"{engine} editor is not managed by ob.";
            var kept = owned.Keys.Where(Changed).ToArray();
            foreach (string name in owned.Keys.Except(kept, Paths)) changes.Add(name, null);
            changes.Add(record, null);
            Apply(root, changes);
            // Unity discovers embedded packages by directory. Remove only empty owned paths.
            foreach (var directory in owned.Keys.Select(n => Path.GetDirectoryName(SafePath(root, n))!).Distinct(Paths))
            {
                for (string? path = directory; path != null; path = Path.GetDirectoryName(path))
                {
                    try { if (Directory.Exists(path)) Directory.Delete(path, recursive: false); }
                    catch (IOException) { break; }
                    catch (UnauthorizedAccessException) { break; }
                    if (DeploymentPaths.PathsEqual(path, Path.Combine(root, prefix))) break;
                }
            }
            return $"{engine} editor removed." + (kept.Length == 0 ? "" : " Kept modified files: " + string.Join(", ", kept));
        }

        var references = unity ? Array.Empty<(string Name, string? Version)>() : GodotReferences(root);
        string? runtime = unity ? UnityProject.FrameworkVersion(root)
            : references.Select(x => x.Version).FirstOrDefault(v => NuGetVersion.TryParse(v, out _));
        version ??= runtime ?? old?.Version ?? UnityPackageInstaller.DefaultVersion;
        if (!NuGetVersion.TryParse(version, out var parsed) || parsed.ToNormalizedString() != version)
            throw new DeploymentException("Specify an exact normalized editor version.");
        string file = $"ObFramework.Editor.{engine}.{version}.zip";
        string archive = source == null ? SafePath(root, ".obf/editor-packages/" + file)
            : Directory.Exists(source) ? Path.Combine(source, file) : source;
        if (!File.Exists(archive))
        {
            if (action == "init" && source == null)
                return $"Editor unchanged. To install, run ob editor install --version {version} --source <path-to-{file}>.";
            throw new DeploymentException($"Editor release not found: {archive}");
        }
        if (runtime != null && !VersionComparer.VersionRelease.Equals(parsed, NuGetVersion.Parse(runtime)))
            throw new DeploymentException($"Editor {version} requires matching {engine} packages (found {runtime}).");
        var files = ReadRelease(archive, prefix, engine.ToString(), version);
        if (!(status ?? (runtime != null || references.Length > 0)))
        {
            string host = prefix + (unity ? "Editor/" : "") + "ObfEditorStatus.cs";
            string entry = prefix + (unity ? "Editor/ObfUnityStatus.cs" : "ObfGodotEditor.cs");
            files[host] = DeploymentText.Encode("// Reinstall after adding the runtime to enable editor status.\n");
            files[entry] = DeploymentText.Encode("#define OBF_NO_EDITOR_STATUS\n" + DeploymentText.Decode(files[entry]));
        }

        string Conflict(string name)
        {
            string message = $"Editor unchanged. Preserve or merge '{name}' before retrying.";
            if (action == "init") return message;
            throw new DeploymentException(message);
        }

        if (unity)
        {
            var conflict = MigrateUnity(root, changes, files.Keys);
            if (conflict != null) return Conflict(conflict);
        }
        else
        {
            if (old == null) AdoptGodot(root, owned);
            if (!File.Exists(SafePath(root, Example))) changes.Add(Example, files[Example]);
            files.Remove(Example);
        }

        foreach (string name in owned.Keys)
        {
            if (Changed(name)) return Conflict(name);
            if (!files.ContainsKey(name)) changes.Add(name, null);
        }
        foreach (var (name, content) in files)
        {
            string path = SafePath(root, name);
            if (!owned.ContainsKey(name) && File.Exists(path))
            {
                // Old Godot plugin.cfg had no ownership header. Adopt only the original file.
                if (name != Addon + "plugin.cfg" || !OriginalConfig(path)) return Conflict(name);
            }
            changes.Add(name, content);
        }
        var receipt = new Receipt(engine.ToString(), version,
            files.ToDictionary(x => x.Key, x => DeploymentHash.ComputeSha256(x.Value), Paths));
        changes.Add(record, JsonSerializer.SerializeToUtf8Bytes(receipt));
        Apply(root, changes);
        return $"{engine} editor {version} installed." +
            (unity ? "" : " Build the project and enable addons/obf/plugin.cfg in Project Settings.");
    }

    private static (string Name, string? Version)[] GodotReferences(string root) =>
        Directory.EnumerateFiles(root, "*.csproj").SelectMany(path => XDocument.Load(path).Descendants())
            .Where(e => e.Name.LocalName is "PackageReference" or "ProjectReference" or "Reference")
            .Select(e =>
            {
                var include = ((string?)e.Attribute("Include") ?? "").Replace('\\', '/');
                string name = include.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileNameWithoutExtension(include) : include.Split(',')[0];
                return (Name: name, Version: (string?)e.Attribute("VersionOverride") ??
                    (string?)e.Attribute("Version") ?? (string?)e.Element("Version"));
            }).Where(x => x.Name is "ObFramework.Godot" or "ObFramework.Plugins.Core" or "ObFramework.Plugins.Godot").ToArray();

    private static void ValidateName(string name, string prefix)
    {
        if (!name.StartsWith(prefix, StringComparison.Ordinal) ||
            DeploymentPaths.NormalizeRelative(name, "editor file") != name ||
            name.Split('/').Any(part => part.EndsWith('.') || part.EndsWith(' ') || part.Contains(':')) ||
            Path.GetExtension(name) is not (".cs" or ".asmdef" or ".meta" or ".json" or ".cfg" or ".md"))
            throw new DeploymentException($"Invalid editor file '{name}'.");
    }

    private static Dictionary<string, byte[]> ReadRelease(string path, string prefix, string engine, string version)
    {
        using var zip = ZipFile.OpenRead(path);
        var result = new Dictionary<string, byte[]>(Paths);
        long remaining = 16 * 1024 * 1024;
        foreach (var item in zip.Entries)
        {
            string name = item.FullName;
            if (name.EndsWith('/') && item.Length == 0) continue;
            if (name != "editor.json" && !(prefix == Addon && name == Example)) ValidateName(name, prefix);
            if ((remaining -= item.Length) < 0 || result.Count >= 512 || item.Length == 0 || result.ContainsKey(name))
                throw new DeploymentException($"Invalid or duplicate editor entry '{name}'.");
            var bytes = new byte[(int)item.Length];
            using var input = item.Open();
            input.ReadExactly(bytes);
            if (input.ReadByte() != -1) throw new DeploymentException($"Invalid size for {name}.");
            result.Add(name, bytes);
        }

        string Require(string name) => result.TryGetValue(name, out var data) ? DeploymentText.Decode(data)
            : throw new DeploymentException($"Incomplete editor release: missing {name}.");
        using var descriptor = JsonDocument.Parse(Require("editor.json"));
        if (descriptor.RootElement.GetProperty("engine").GetString() != engine ||
            descriptor.RootElement.GetProperty("version").GetString() != version)
            throw new DeploymentException($"Expected {engine} editor {version}.");
        result.Remove("editor.json");

        var editor = prefix == Upm ? Upm + "Editor/" : Addon;
        Require(editor + "ObfEditorStatus.cs");
        foreach (string type in new[] { "EditorNaming", "UIRegistryEmitter", "UIRegistryResolvedEntry", "UISetupPaths" })
            Require(editor + "Core/" + type + ".cs");
        if (prefix == Upm)
        {
            using var package = JsonDocument.Parse(Require(Upm + "package.json"));
            using var asmdef = JsonDocument.Parse(Require(editor + "ObFramework.Adapter.Unity.Editor.asmdef"));
            if (package.RootElement.GetProperty("name").GetString() != "com.obframework.editor" ||
                package.RootElement.GetProperty("version").GetString() != version ||
                !asmdef.RootElement.GetProperty("includePlatforms").EnumerateArray().Select(p => p.GetString()).SequenceEqual(["Editor"]))
                throw new DeploymentException("Invalid Unity editor package.");
            Require(editor + "ObfUnityStatus.cs");
            Require(editor + "ObfUiMenus.cs");
        }
        else
        {
            Require(Example);
            Require(Addon + "ObfGodotEditor.cs");
            var config = Require(Addon + "plugin.cfg").Replace("\r\n", "\n").Split('\n');
            if (!config.Contains("script=\"ObfGodotEditor.cs\"") || !config.Contains($"version=\"{version}\""))
                throw new DeploymentException("Invalid Godot plugin.cfg.");
        }
        return result;
    }

    private static string? MigrateUnity(string root, Dictionary<string, byte[]?> changes, IEnumerable<string> incoming)
    {
        var manifest = OwnedDeploymentManifest.TryLoad(SafePath(root, LegacyPlan));
        var files = manifest?.Files ?? Array.Empty<OwnedDeploymentFile>();
        var remaining = new List<OwnedDeploymentFile>();
        foreach (var entry in files)
        {
            if (!entry.Path.StartsWith(LegacyEditor, StringComparison.Ordinal))
            {
                remaining.Add(entry);
                continue;
            }
            ValidateName(entry.Path, LegacyEditor);
            var path = SafePath(root, entry.Path);
            if (File.Exists(path) && DeploymentHash.ComputeSha256(File.ReadAllBytes(path)) != entry.Sha256)
                return entry.Path;
            changes.Add(entry.Path, null);
        }
        // Untracked legacy sources would compile beside the new asmdef.
        foreach (var name in incoming.Where(k => k.StartsWith(Upm + "Editor/", StringComparison.Ordinal))
                     .Select(k => k[(Upm.Length + "Editor/".Length)..]))
        {
            var relative = LegacyEditor + name;
            if (!changes.ContainsKey(relative) && File.Exists(SafePath(root, relative))) return relative;
        }
        if (remaining.Count != files.Count)
            changes.Add(LegacyPlan, DeploymentText.Encode(OwnedDeploymentManifest.ForFiles(remaining).ToJson()));
        return null;
    }

    private static bool OriginalConfig(string path) =>
        DeploymentHash.ComputeSha256(File.ReadAllText(path).Replace("\r\n", "\n").Trim()) ==
            "7bdb0996853408b893cf6b76609f1d9fe3329655de3db30265bd292f95167c96";

    private static void AdoptGodot(string root, Dictionary<string, string> owned)
    {
        foreach (string name in new[] { "ObfGodotEditor", "ObfEditorStatus", "Core/EditorDiagnostic",
            "Core/EditorGenerationResult", "Core/EditorNaming", "Core/UIRegistryGeneration",
            "Core/UIRegistrySourceGenerator", "Core/UISetupSnapshot" })
        {
            var relative = Addon + name + ".cs";
            var path = SafePath(root, relative);
            if (!File.Exists(path)) continue;
            var data = File.ReadAllBytes(path);
            var text = DeploymentText.Decode(data).Replace("\r\n", "\n");
            int split = text.IndexOf('\n');
            if ((split > 0 && text[..split] == Header + DeploymentHash.ComputeSha256(text[(split + 1)..])) ||
                (name == "ObfGodotEditor" && DeploymentHash.ComputeSha256(text) ==
                    "0eaf7b157829620d8f7715eb95de8565daa8b46488f31f9a2b966eb18a9abe87"))
                owned.Add(relative, DeploymentHash.ComputeSha256(data));
        }
    }

    private static string SafePath(string root, string name)
    {
        string path = DeploymentPaths.CombineWithinRoot(root, name, "editor file");
        for (string? part = path; part != null && !DeploymentPaths.PathsEqual(part, root); part = Path.GetDirectoryName(part))
            if (new FileInfo(part).LinkTarget != null || new DirectoryInfo(part).LinkTarget != null)
                throw new DeploymentException($"Editor deployment cannot follow links: {part}");
        return path;
    }

    private static void Apply(string root, Dictionary<string, byte[]?> changes)
    {
        var undo = new Stack<(string Path, byte[]? Content)>();
        try
        {
            foreach (var (name, data) in changes)
            {
                string path = SafePath(root, name);
                var original = File.Exists(path) ? File.ReadAllBytes(path) : null;
                if (original == null ? data == null : data != null && original.AsSpan().SequenceEqual(data)) continue;
                Replace(path, data);
                undo.Push((path, original));
            }
        }
        catch (Exception error)
        {
            var failures = new List<Exception> { error };
            foreach (var (path, content) in undo)
            {
                try { Replace(path, content); }
                catch (Exception rollback) { failures.Add(rollback); }
            }
            if (failures.Count > 1) throw new AggregateException("Editor rollback incomplete.", failures);
            throw;
        }
    }

    private static void Replace(string path, byte[]? content)
    {
        if (content == null) { File.Delete(path); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, content);
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}
