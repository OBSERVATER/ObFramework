using System.Xml.Linq;

namespace ObFramework.Cli.Commands.Init;

internal static class UnrealAdapterProject
{
    private const string OwnerLabel = "ObFrameworkUnrealSharpAdapter";
    private const string ProjectFile = "ObFramework.Adapter.UnrealSharp.csproj";
    private const string PackageId = "ObFramework.UnrealSharp";
    private const string LegacyPackageId = "ObFramework.Adapter.UnrealSharp";

    public static void Install(InitContext context, string directory, string gameProject, string version)
    {
        // Keep this project outside the UnrealSharp script directory so it is registered only by the adapter load order.
        var path = Path.Combine(directory, ProjectFile);
        var project = File.Exists(path) ? XDocument.Load(path) : LoadTemplate();
        if (project.Root?.Elements("PropertyGroup").Any(group => (string?)group.Attribute("Label") == OwnerLabel) != true)
            throw new InvalidOperationException($"An existing project occupies the ObFramework adapter path '{path}'.");

        // ObFramework.UnrealSharp is a source package: the scaffold project compiles and weaves the
        // adapter and plugin sources, so no compiled adapter reference is added here.
        var package = project.Root.Elements("ItemGroup").Elements("PackageReference")
                          .FirstOrDefault(reference => Matches(reference, PackageId))
                      ?? project.Root.Elements("ItemGroup").Elements("PackageReference")
                          .FirstOrDefault(reference => Matches(reference, LegacyPackageId))
                      ?? throw new InvalidOperationException(
                          $"The UnrealSharp adapter project '{path}' must reference the '{PackageId}' package.");
        package.SetAttributeValue("Include", PackageId);
        package.SetAttributeValue("Version", $"[{version}]");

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

    private static bool Matches(XElement reference, string packageId) =>
        string.Equals((string?)reference.Attribute("Include"), packageId, StringComparison.OrdinalIgnoreCase);

    private static XDocument LoadTemplate()
    {
        using var source = typeof(UnrealAdapterProject).Assembly.GetManifestResourceStream("ObFramework.Cli.UnrealBootstrap/" + ProjectFile)
            ?? throw new InvalidOperationException($"Missing UnrealSharp adapter template '{ProjectFile}'.");
        return XDocument.Load(source);
    }
}
