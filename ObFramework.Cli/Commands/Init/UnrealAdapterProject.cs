using System.Xml.Linq;

namespace ObFramework.Cli.Commands.Init;

internal static class UnrealAdapterProject
{
    private const string OwnerLabel = "ObFrameworkUnrealSharpAdapter";
    private const string ProjectFile = "ObFramework.Adapter.UnrealSharp.csproj";
    private const string PackageId = "ObFramework.Adapter.UnrealSharp";

    public static void Install(InitContext context, string directory, string gameProject, string version)
    {
        // Keep this project outside the UnrealSharp script directory so it is registered only by the adapter load order.
        var path = Path.Combine(directory, ProjectFile);
        var project = File.Exists(path) ? XDocument.Load(path) : LoadTemplate();
        if (project.Root?.Elements("PropertyGroup").Any(group => (string?)group.Attribute("Label") == OwnerLabel) != true)
            throw new InvalidOperationException($"An existing project occupies the ObFramework adapter path '{path}'.");

        var package = project.Root.Elements("ItemGroup").Elements("PackageReference")
            .Single(reference => (string?)reference.Attribute("Include") == PackageId);
        package.SetAttributeValue("Version", $"[{version}]");
        EnsurePackage(project.Root, "ObFramework.Plugins.Core", version);
        EnsurePackage(project.Root, "ObFramework.Plugins.UnrealSharp", version);

        var settings = project.Root.Elements("PropertyGroup").Single(group => (string?)group.Attribute("Label") == OwnerLabel);
        if (context.Source is { } source)
            settings.SetElementValue("RestoreAdditionalProjectSources", $"$(RestoreAdditionalProjectSources);{source}");
        ManagedTestScaffold.WriteText(path, project.ToString(), overwrite: true);

        var game = XDocument.Load(gameProject, LoadOptions.PreserveWhitespace);
        var root = game.Root ?? throw new InvalidOperationException($"Missing MSBuild Project in '{gameProject}'.");
        var ns = root.Name.Namespace;
        var relativePath = Path.GetRelativePath(Path.GetDirectoryName(gameProject)!, path).Replace('\\', '/');
        var referenceMatches = root.Elements(ns + "ItemGroup").Elements(ns + "ProjectReference").Any(reference =>
            string.Equals(((string?)reference.Attribute("Include"))?.Replace('\\', '/'), relativePath,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
        if (!referenceMatches)
        {
            root.Add(new XText("\n  "), new XElement(ns + "ItemGroup", new XText("\n    "),
                new XElement(ns + "ProjectReference", new XAttribute("Include", relativePath)), new XText("\n  ")), new XText("\n"));
            ManagedTestScaffold.WriteText(gameProject, game.ToString(SaveOptions.DisableFormatting), overwrite: true);
        }
    }

    /// <summary>Adds an official plugin package reference when the adapter project does not have one.</summary>
    private static void EnsurePackage(XElement project, string packageId, string version)
    {
        var existing = project.Elements("ItemGroup").Elements("PackageReference")
            .FirstOrDefault(reference => string.Equals((string?)reference.Attribute("Include"), packageId, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.SetAttributeValue("Version", $"[{version}]");
            return;
        }

        project.Add(new XText("\n  "), new XElement("ItemGroup", new XText("\n    "),
            new XElement("PackageReference", new XAttribute("Include", packageId), new XAttribute("Version", $"[{version}]")),
            new XText("\n  ")));
    }

    private static XDocument LoadTemplate()
    {
        using var source = typeof(UnrealAdapterProject).Assembly.GetManifestResourceStream("ObFramework.Cli.UnrealBootstrap/" + ProjectFile)
            ?? throw new InvalidOperationException($"Missing UnrealSharp adapter template '{ProjectFile}'.");
        return XDocument.Load(source);
    }
}
