using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using NuGet.Versioning;
using ObFramework.Cli.Commands.Plugin;
using ObFramework.Utility.Pipeline;

namespace ObFramework.Cli.Commands.Init;

internal sealed class UnrealInitStep : IPipelineStep<InitContext>
{
    private const string PackageId = "ObFramework.UnrealSharp";
    private const string AdapterAssemblyName = "ObFramework.Adapter.UnrealSharp";
    private const string LauncherName = "ObFrameworkLauncher.cs";
    private const string FeedLabel = "ObFrameworkUnreal";
    // The original CLI launcher contained the application inline. Only upgrade that exact starter.
    private const string OriginalLauncherHash = "5CE24F3E241146DDBD2C954615151CC31B0F262D93660B82189AD84F9CDAD320";

    private const string PreviousRegistryLauncherHash = "0511F69631572590B03D790CC06D252B1B85C6DBE149C504EEF0FAEB832A3CC4";

    public StepResult Execute(ref InitContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var project = new UnrealGameProject(context);
        if (context.SkipPackages)
        {
            var target = project.FindManagedProject(context) ?? project.DefaultManagedProject;
            if (File.Exists(target)) ImportPlugins(context, target);
            context.Source ??= ReadProjectFeed(target);
            var tests = CreateTestScaffold(context, target);
            tests.InstallBusinessSource();
            tests.InstallTests(context, ManagedTestScaffold.ReadRestoredRuntimeVersion(target));
            Console.WriteLine("Init: skipped UnrealSharp package installation.");
            return StepResult.Continue;
        }

        if (!NuGetVersion.TryParse(context.PackageVersion, out var version))
            throw new ArgumentException($"Invalid ObFramework package version '{context.PackageVersion}'.");

        var csproj = project.FindOrCreateManagedProject(context);
        context.Source ??= ReadProjectFeed(csproj);
        var scaffold = CreateTestScaffold(context, csproj);
        var adapterVersion = version.ToNormalizedString();
        UnrealAdapterProject.Install(context, project.AdapterDirectory, csproj, adapterVersion);
        AddPackageReference(csproj, adapterVersion, explicitVersion: true, context.Source);
        scaffold.InstallBusinessSource();
        ImportPlugins(context, csproj);
        InstallLauncher(Path.GetDirectoryName(csproj)!);
        project.BuildManagedProjects(context);

        var adapter = Path.Combine(project.ManagedOutput, AdapterAssemblyName + ".dll");
        var manifest = Path.Combine(project.ManagedOutput, "ObFramework.LoadOrder.json");
        if (!File.Exists(adapter) || !File.Exists(manifest))
            throw new InvalidOperationException($"The UnrealSharp build must stage '{adapter}' and '{manifest}'. Check the package version and build output.");

        scaffold.InstallTests(context, ManagedTestScaffold.ReadRestoredRuntimeVersion(csproj));

        Console.WriteLine($"Init: UnrealSharp adapter built into '{project.ManagedOutput}'.");
        Console.WriteLine($"Init: Open the Unreal Editor and place AObFrameworkLauncher in the startup map ({LauncherName}).");
        return StepResult.Continue;
    }

    private static ManagedTestScaffold CreateTestScaffold(InitContext context, string project) => new(context.Root,
        Path.Combine(Path.GetDirectoryName(project)!, ManagedTestScaffold.BusinessDirectoryName));

    private static string? ReadProjectFeed(string path)
    {
        if (!File.Exists(path)) return null;
        var project = XDocument.Load(path).Root;
        if (project == null) return null;
        var ns = project.Name.Namespace;
        var value = (string?)project.Elements(ns + "PropertyGroup").FirstOrDefault(group =>
            (string?)group.Attribute("Label") == FeedLabel)?.Element(ns + "RestoreAdditionalProjectSources");
        const string prefix = "$(RestoreAdditionalProjectSources);";
        return value != null && value.StartsWith(prefix, StringComparison.Ordinal) ? value[prefix.Length..] : null;
    }

    private static void AddPackageReference(string path, string version, bool explicitVersion, string? source)
    {
        var document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
        var project = document.Root ?? throw new InvalidOperationException($"Missing MSBuild Project in '{path}'.");
        var ns = project.Name.Namespace;
        if (project.Name.LocalName != "Project")
            throw new InvalidOperationException($"Missing MSBuild Project in '{path}'.");

        var references = project.Elements(ns + "ItemGroup").Elements(ns + "PackageReference")
            .Where(reference => string.Equals((string?)reference.Attribute("Include"), PackageId, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (references.Length > 1)
            throw new InvalidOperationException($"Multiple package references to {PackageId} in '{path}'.");

        var original = document.ToString(SaveOptions.DisableFormatting);
        if (references.Length == 0)
        {
            var reference = new XElement(ns + "PackageReference", new XAttribute("Include", PackageId));
            SetVersion(reference, version);
            AddGroup(project, "ItemGroup", reference);
        }
        else if (explicitVersion)
        {
            SetVersion(references[0], version);
        }

        if (source != null)
        {
            var sources = project.Elements(ns + "PropertyGroup")
                .SingleOrDefault(group => (string?)group.Attribute("Label") == FeedLabel);
            var value = $"$(RestoreAdditionalProjectSources);{source}";
            if (sources == null)
            {
                sources = AddGroup(project, "PropertyGroup", new XElement(ns + "RestoreAdditionalProjectSources", value));
                sources.SetAttributeValue("Label", FeedLabel);
            }
            else
            {
                sources.SetElementValue(ns + "RestoreAdditionalProjectSources", value);
            }
        }

        if (document.ToString(SaveOptions.DisableFormatting) == original)
            return;

        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            document.Save(temporary, SaveOptions.DisableFormatting);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void SetVersion(XElement reference, string version)
    {
        var ns = reference.Name.Namespace;
        var metadata = reference.Elements().Where(element => element.Name.LocalName is "Version" or "VersionOverride").ToArray();
        var packageVersion = new XElement(ns + "Version", new XAttribute("Condition", "'$(ManagePackageVersionsCentrally)' != 'true'"), $"[{version}]");
        var versionOverride = new XElement(ns + "VersionOverride", new XAttribute("Condition", "'$(ManagePackageVersionsCentrally)' == 'true'"), $"[{version}]");
        if (metadata.Length == 2 && XNode.DeepEquals(metadata[0], packageVersion) && XNode.DeepEquals(metadata[1], versionOverride))
            return;

        reference.SetAttributeValue("Version", null);
        reference.SetAttributeValue("VersionOverride", null);
        metadata.Remove();
        reference.Add(packageVersion, versionOverride);
    }

    private static XElement AddGroup(XElement project, string name, XElement value)
    {
        var group = new XElement(project.Name.Namespace + name, new XText("\n    "), value, new XText("\n  "));
        if (project.LastNode is XText whitespace && string.IsNullOrWhiteSpace(whitespace.Value))
            whitespace.AddBeforeSelf(new XText("\n  "), group);
        else
            project.Add(new XText("\n  "), group, new XText("\n"));
        return group;
    }

    private static void ImportPlugins(InitContext context, string csproj) =>
        PluginMsBuildIntegrator.EnsureImport(csproj, Path.Combine(context.Root, ".obf", PluginMsBuildIntegrator.PropsFileName));

    private static void InstallLauncher(string managedProjectDir)
    {
        var path = Path.Combine(managedProjectDir, LauncherName);
        var replace = File.Exists(path);
        if (replace && Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            File.ReadAllText(path).ReplaceLineEndings("\n").TrimEnd()))) is not (OriginalLauncherHash or PreviousRegistryLauncherHash))
            return;

        using var source = typeof(UnrealInitStep).Assembly.GetManifestResourceStream("ObFramework.Cli.UnrealBootstrap/" + LauncherName)
            ?? throw new InvalidOperationException($"Missing UnrealSharp bootstrap template '{LauncherName}'.");
        using var reader = new StreamReader(source);
        ManagedTestScaffold.WriteText(path, reader.ReadToEnd(), overwrite: replace);
    }
}
