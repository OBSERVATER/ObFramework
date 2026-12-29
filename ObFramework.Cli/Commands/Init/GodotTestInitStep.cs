using System.Xml.Linq;
using ObFramework.Cli.Commands.Plugin;
using ObFramework.Utility.Pipeline;

namespace ObFramework.Cli.Commands.Init;

internal sealed class GodotTestInitStep : IPipelineStep<InitContext>
{
    private const string Label = "ObFrameworkGodotTestScaffold";

    public StepResult Execute(ref InitContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var projects = Directory.EnumerateFiles(context.Root, "*.csproj")
            .Select(path => (Path: path, Document: XDocument.Load(path, LoadOptions.PreserveWhitespace)))
            .Where(project => IsGodotProject(project.Document.Root)).ToArray();
        var scaffold = new ManagedTestScaffold(context.Root, Path.Combine(context.Root, ManagedTestScaffold.BusinessDirectoryName));
        var installedVersion = projects.Select(project => GetPackageVersion(project.Document.Root!))
            .FirstOrDefault(version => version != null);
        scaffold.InstallBusinessSource();
        scaffold.InstallTests(context, installedVersion);
        ManagedTestScaffold.WriteText(Path.Combine(context.Root, "Tests/.gdignore"), "");

        foreach (var (path, document) in projects)
        {
            ConfigureProject(path, document, context.SkipPackages);
            PluginMsBuildIntegrator.EnsureImport(path, Path.Combine(context.Root, ".obf", PluginMsBuildIntegrator.PropsFileName));
        }

        if (projects.Length == 0)
            Console.WriteLine("Init: when you add a Godot C# project, rerun init to connect the shared sources and exclude the tests from its build.");
        return StepResult.Continue;
    }

    private static bool IsGodotProject(XElement? project)
    {
        if (project?.Name.LocalName != "Project") return false;
        var sdk = (string?)project.Attribute("Sdk") ?? (string?)project.Element(project.Name.Namespace + "Sdk")?.Attribute("Name");
        return sdk == "Godot.NET.Sdk" || sdk?.StartsWith("Godot.NET.Sdk/", StringComparison.OrdinalIgnoreCase) == true;
    }

    private static string? GetPackageVersion(XElement project) => project.Elements(project.Name.Namespace + "ItemGroup")
        .Where(group => (string?)group.Attribute("Label") != Label)
        .SelectMany(group => group.Elements(project.Name.Namespace + "PackageReference"))
        .Where(reference => string.Equals((string?)reference.Attribute("Include"), "ObFramework", StringComparison.OrdinalIgnoreCase))
        .Select(reference => ManagedTestScaffold.ReadVersion((string?)reference.Attribute("VersionOverride") ??
            (string?)reference.Element(project.Name.Namespace + "VersionOverride") ?? (string?)reference.Attribute("Version") ??
            (string?)reference.Element(project.Name.Namespace + "Version")))
        .FirstOrDefault(version => version != null);

    private static void ConfigureProject(string path, XDocument document, bool skipPackages)
    {
        var project = document.Root!;
        var ns = project.Name.Namespace;
        var oldItems = project.Elements(ns + "ItemGroup").SingleOrDefault(group => (string?)group.Attribute("Label") == Label);
        var oldImport = project.Elements(ns + "Import").SingleOrDefault(import => (string?)import.Attribute("Label") == Label);
        var references = project.Elements(ns + "ItemGroup").Where(group => group != oldItems)
            .SelectMany(group => group.Elements()).Where(item => item.Name.LocalName is "Reference" or "Analyzer" or "PackageReference" or "ProjectReference")
            .Select(GetReferenceName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hasRuntime = references.Contains("ObFramework") || references.Contains("ObFramework.Godot") || references.Contains("ObFramework.Adapter.Godot");
        var installRuntime = !hasRuntime && (!skipPackages || oldItems?.Element(ns + "PackageReference") != null);

        var items = new XElement(ns + "ItemGroup", new XAttribute("Label", Label),
            new XElement(ns + "Compile", new XAttribute("Remove", "Tests/Game.Core/**/*.cs;Tests/Game.Core.Tests/**/*.cs")));
        if (!hasRuntime && !installRuntime)
            items.Add(new XElement(ns + "Compile", new XAttribute("Remove", ManagedTestScaffold.BusinessDirectoryName + "/**/*.cs;ObFramework/Generated/GeneratedPluginRegistry.g.cs")));
        if (installRuntime)
        {
            // ObFramework.Plugins.Core comes transitively from ObFramework.Godot.
            foreach (string packageId in new[] { "ObFramework", "ObFramework.Godot" })
            {
                items.Add(new XElement(ns + "PackageReference", new XAttribute("Include", packageId),
                    new XElement(ns + "Version", new XAttribute("Condition", "'$(ManagePackageVersionsCentrally)' != 'true'"), "$(ObFrameworkPackageVersion)"),
                    new XElement(ns + "VersionOverride", new XAttribute("Condition", "'$(ManagePackageVersionsCentrally)' == 'true'"), "$(ObFrameworkPackageVersion)")));
            }
        }
        var adapterSuppliesAnalyzers = project.Elements(ns + "ItemGroup").Elements(ns + "PackageReference")
            .Any(item => string.Equals((string?)item.Attribute("Include"), "ObFramework.Godot", StringComparison.OrdinalIgnoreCase) ||
                string.Equals((string?)item.Attribute("Include"), "ObFramework.Adapter.Godot", StringComparison.OrdinalIgnoreCase)
                && !((string?)item.Attribute("ExcludeAssets") ?? (string?)item.Element(ns + "ExcludeAssets") ?? "")
                    .Split(';').Any(asset => asset.Trim().Equals("analyzers", StringComparison.OrdinalIgnoreCase) ||
                                            asset.Trim().Equals("all", StringComparison.OrdinalIgnoreCase)));
        if (hasRuntime && !adapterSuppliesAnalyzers && !references.Contains("ObFramework.Generator"))
            items.Add(new XElement(ns + "Analyzer", new XAttribute("Include", "Tests/Analyzers/ObFramework.Generator.dll")));

        // Godot loads the game as a library. Its editor cannot rely on the developer's NuGet cache.
        var oldProperties = project.Elements(ns + "PropertyGroup").SingleOrDefault(group => (string?)group.Attribute("Label") == Label);
        var needsPluginAssemblies = installRuntime || references.Overlaps(new[] { "ObFramework.Godot", "ObFramework.Plugins.Godot", "ObFramework.Plugins.Core" });
        var properties = needsPluginAssemblies
            ? new XElement(ns + "PropertyGroup", new XAttribute("Label", Label),
                new XElement(ns + "CopyLocalLockFileAssemblies", new XAttribute("Condition", "'$(CopyLocalLockFileAssemblies)' == ''"), "true"))
            : null;
        var import = new XElement(ns + "Import", new XAttribute("Label", Label), new XAttribute("Project", ManagedTestScaffold.SettingsFile));
        if (XNode.DeepEquals(oldProperties, properties) && XNode.DeepEquals(oldItems, items) && XNode.DeepEquals(oldImport, import)) return;
        oldProperties?.Remove();
        oldItems?.Remove();
        oldImport?.Remove();
        project.Add(import, properties, items);
        ManagedTestScaffold.WriteText(path, document.ToString(SaveOptions.DisableFormatting), overwrite: true);
    }

    private static string GetReferenceName(XElement item)
    {
        var include = ((string?)item.Attribute("Include") ?? "").Replace('\\', '/');
        return item.Name.LocalName is "ProjectReference" or "Analyzer"
            ? Path.GetFileNameWithoutExtension(include)
            : include.Split(',')[0];
    }
}
