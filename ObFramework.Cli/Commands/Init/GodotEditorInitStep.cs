using System.Xml.Linq;
using ObFramework.Cli.Deployment;
using ObFramework.Utility.Pipeline;

namespace ObFramework.Cli.Commands.Init;

internal sealed class GodotEditorInitStep : IPipelineStep<InitContext>
{
    private const string LegacyEntryHash = "0eaf7b157829620d8f7715eb95de8565daa8b46488f31f9a2b966eb18a9abe87";
    private const string Header = "// ObFramework Godot deployment SHA256 ";

    public StepResult Execute(ref InitContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        string root = context.Root;
        var addon = Path.Combine(root, "addons", "obf");
        Directory.CreateDirectory(addon);
        CopyIfMissing("plugin.cfg", Path.Combine(addon, "plugin.cfg"));
        CopyIfMissing("obf-ui.example.json", Path.Combine(root, "obf-ui.example.json"));

        // An initial --skip-packages scaffold may have no runtime assemblies yet.
        bool status = !context.SkipPackages || Directory.EnumerateFiles(root, "*.csproj")
            .SelectMany(path => XDocument.Load(path).Descendants())
            .Where(e => e.Name.LocalName is "PackageReference" or "ProjectReference" or "Reference")
            .Select(e => ((string?)e.Attribute("Include") ?? "").Replace('\\', '/'))
            .Select(include => include.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileNameWithoutExtension(include) : include.Split(',')[0])
            .Any(name => name is "ObFramework.Godot" or "ObFramework.Plugins.Core" or "ObFramework.Plugins.Godot");
        string define = status ? "" : "#define OBF_NO_EDITOR_STATUS\n";
        Install(Path.Combine(addon, "ObfEditorStatus.cs"),
            status ? Read("ObfEditorStatus.cs") : "// Rerun ob init after adding the Godot packages.\n");
        // Share the engine-free UI source helpers. Keep local copies separate from manual Editor.Core references.
        foreach (string helper in new[] { "EditorDiagnostic", "EditorGenerationResult", "EditorNaming", "UIRegistryGeneration", "UIRegistrySourceGenerator", "UISetupSnapshot" })
        {
            string source = Read("Core/" + helper + ".cs", "Unity")
                .Replace("namespace ObFramework.Editor.Core", "namespace ObFramework.Editor.GodotUI");
            Install(Path.Combine(addon, "Core", helper + ".cs"), "#if TOOLS\n" + source + "\n#endif\n");
        }
        Install(Path.Combine(addon, "ObfGodotEditor.cs"), define + Read("ObfGodotEditor.cs"), LegacyEntryHash);
        Console.WriteLine("Init: build the Godot project and enable addons/obf/plugin.cfg in Project Settings.");
        if (!status) Console.WriteLine("Init: add the ObFramework.Godot package and rerun init to include editor status.");
        return StepResult.Continue;
    }

    private static string Read(string name, string engine = "Godot")
    {
        var assembly = typeof(GodotEditorInitStep).Assembly;
        string expected = "ObFramework.Cli." + engine + "EditorDeploy/" + name;
        string key = assembly.GetManifestResourceNames().Single(n => n.Replace('\\', '/') == expected);
        using var reader = new StreamReader(assembly.GetManifestResourceStream(key)!);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }

    private static void Install(string path, string source, string? legacyHash = null)
    {
        var content = Header + DeploymentHash.ComputeSha256(source) + "\n" + source;
        if (File.Exists(path))
        {
            var existing = File.ReadAllText(path).Replace("\r\n", "\n");
            if (existing == content) return;
            int split = existing.IndexOf('\n');
            bool owned = split > 0 && existing.Substring(0, split) ==
                Header + DeploymentHash.ComputeSha256(existing.Substring(split + 1));
            if (!owned && DeploymentHash.ComputeSha256(existing) != legacyHash)
            {
                Console.WriteLine($"Init: kept modified Godot file '{path}'. Merge editor updates manually.");
                return;
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static void CopyIfMissing(string name, string destination)
    {
        if (File.Exists(destination)) return;
        using var source = typeof(GodotEditorInitStep).Assembly.GetManifestResourceStream("ObFramework.Cli.GodotEditorDeploy/" + name)
            ?? throw new InvalidOperationException($"Missing embedded Godot editor file: {name}");
        using var target = File.Open(destination, FileMode.CreateNew);
        source.CopyTo(target);
    }
}
