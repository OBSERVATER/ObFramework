using System.Xml.Linq;
using NuGet.Versioning;
using ObFramework.Cli.Commands.Config;
using ObFramework.Cli.Deployment;

namespace ObFramework.Cli.Unity;

internal static class UnityAnalyzers
{
    public static DeploymentResult Deploy(string root, UnityEditorDeployer deployer, DeploymentOptions? options = null)
    {
        root = Path.GetFullPath(root);
        if (!ValidatePackages(root)) return deployer.Deploy(root, options);

        // Check both DLL/meta pairs before retiring any part of the offline installation.
        var preview = deployer.Remove(root, new DeploymentOptions { DryRun = true });
        foreach (var entry in deployer.Manifest.Files)
        {
            if (File.Exists(Path.Combine(root, entry.Target)) &&
                !preview.Changes.Any(c => c.Path.Equals(entry.Target, StringComparison.OrdinalIgnoreCase) &&
                                          c.Change == DeploymentChangeKind.Removed))
                throw new DeploymentException($"Modified or unowned analyzer file '{entry.Target}'. Preserve it outside the project before retrying.");
        }

        Console.WriteLine("Unity: using the generators restored by NuGetForUnity.");
        if (preview.Changes.Count == 0) return new DeploymentResult([], [], options?.DryRun == true);
        return options?.DryRun == true ? preview : deployer.Remove(root, options);
    }

    // Resolve only the versions selected by packages.config. Stray DLLs remain visible to OBD050.
    public static bool ValidatePackages(string root)
    {
        var layout = new NuGetLayout(root);
        if (!File.Exists(layout.Packages)) return false;
        // An external NuGet repository cannot supply Unity-imported analyzers.
        if (!SetupConfigPaths.IsPathWithinRoot(Path.Combine(root, "Assets"), layout.Repository) &&
            !SetupConfigPaths.IsPathWithinRoot(Path.Combine(root, "Packages"), layout.Repository)) return false;
        var packages = XDocument.Load(layout.Packages).Root?.Elements("package").ToArray()
            ?? throw new DeploymentException("Invalid packages.config.");
        string? Folder(string id)
        {
            var entry = packages.SingleOrDefault(p => id.Equals((string?)p.Attribute("id"), StringComparison.OrdinalIgnoreCase));
            if (entry == null) return null;
            var version = (string?)entry.Attribute("version");
            if (!NuGetVersion.TryParse(version, out _)) throw new DeploymentException($"Invalid version for {id}.");
            return Path.Combine(layout.Repository, $"{id}.{version}", "analyzers", "dotnet", "cs");
        }

        var core = Folder("ObFramework");
        var unity = Folder("ObFramework.Unity");
        if (!Directory.Exists(core) && !Directory.Exists(unity)) return false;
        if (core == null || unity == null)
            throw new DeploymentException("Incomplete Unity analyzer packages. Restore ObFramework and ObFramework.Unity together.");

        var source = EmbeddedDeployableFileSource.CreateDefault();
        void Verify(string folder, string name)
        {
            var dll = Path.Combine(folder, name);
            if (!File.Exists(dll) || !source.TryRead("Analyzers/" + name, out var expected) ||
                !File.ReadAllBytes(dll).AsSpan().SequenceEqual(expected))
                throw new DeploymentException($"Missing or mismatched analyzer '{dll}'. Restore the packages with the matching CLI.");
            if (!File.Exists(dll + ".meta") || !File.ReadLines(dll + ".meta").Any(line => line.Trim() == "- RoslynAnalyzer"))
                throw new DeploymentException($"Missing RoslynAnalyzer label: {dll}.meta. Repair the NuGetForUnity restore.");
        }
        Verify(core, "ObFramework.Generator.dll");
        Verify(unity, "ObFramework.Generator.Unity.dll");
        return true;
    }
}
