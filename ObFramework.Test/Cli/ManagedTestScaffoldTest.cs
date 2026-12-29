using System.Xml.Linq;
using ObFramework.Cli.Commands.Init;
using ObFramework.Cli.Commands.Plugin;
using ObFramework.Cli.Core;
using ObFramework.Core;
using ObFramework.Utility.Enums;

namespace ObFramework.Test.Cli;

[TestFixture]
public class ManagedTestScaffoldTest
{
    private string _root = null!;

    [SetUp]
    public void CreateProject()
    {
        _root = Path.Combine(Path.GetTempPath(), "obf-managed-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void RemoveProject() => Directory.Delete(_root, recursive: true);

    [TestCase(false, "ObFrameworkCore/GameApplication.cs")]
    [TestCase(true, "Script/ManagedExample/ObFrameworkCore/GameApplication.cs")]
    public void InitScaffoldsEngineIndependentTestsAndPreservesProjectEdits(bool unreal, string sourcePath)
    {
        File.WriteAllText(At(unreal ? "Example.uproject" : "project.godot"), "{}");
        var engine = unreal ? EEngineKind.UnrealSharp : EEngineKind.Godot;

        Init(engine, "1.2.3", "D:/LocalFeed");

        Assert.That(File.Exists(At(sourcePath)), Is.True);
        Assert.That(File.Exists(At("Tests/Analyzers/ObFramework.Generator.dll")), Is.True);
        var core = XDocument.Load(At(ManagedTestScaffold.CoreProject));
        var tests = XDocument.Load(At(ManagedTestScaffold.TestProject));
        Assert.That((string?)core.Root?.Attribute("Sdk"), Is.EqualTo("Microsoft.NET.Sdk"));
        Assert.That(core.Descendants("PackageReference").Select(item => (string?)item.Attribute("Include")), Is.EqualTo(new[] { "ObFramework" }));
        Assert.That((string?)tests.Descendants("ProjectReference").Single().Attribute("Include"), Is.EqualTo("../Game.Core/Game.Core.csproj"));

        var testSource = At("Tests/Game.Core.Tests/GameApplicationTests.cs");
        File.AppendAllText(At(sourcePath), "// Business edit");
        File.AppendAllText(testSource, "// Test edit");

        Init(engine, "2.0.0");

        Assert.That(File.ReadAllText(At(sourcePath)), Does.EndWith("// Business edit"));
        Assert.That(File.ReadAllText(testSource), Does.EndWith("// Test edit"));
        var settings = XDocument.Load(At(ManagedTestScaffold.SettingsFile));
        Assert.That(settings.Descendants("ObFrameworkPackageVersion").Single().Value, Is.EqualTo("[2.0.0]"));
        Assert.That(settings.Descendants("RestoreAdditionalProjectSources").Single().Value, Does.EndWith("D:/LocalFeed"));
    }

    [Test]
    public void GodotGameKeepsItsRuntimeReferenceAndExcludesGeneratedTests()
    {
        File.WriteAllText(At("project.godot"), "{}");
        var project = At("Example.csproj");
        File.WriteAllText(project, """
            <Project Sdk="Godot.NET.Sdk/4.7.2">
              <ItemGroup><PackageReference Include="ObFramework" Version="[1.2.3]" /></ItemGroup>
            </Project>
            """);

        Init(EEngineKind.Godot, "9.0.0", skipPackages: false);
        Init(EEngineKind.Godot, "9.0.0", skipPackages: false);

        var document = XDocument.Load(project);
        Assert.That((string?)document.Descendants("PackageReference").Single().Attribute("Version"), Is.EqualTo("[1.2.3]"));
        Assert.That((string?)document.Descendants("Compile").Single().Attribute("Remove"), Does.Contain("Tests/Game.Core.Tests/**/*.cs"));
        Assert.That(XDocument.Load(At(ManagedTestScaffold.SettingsFile)).Descendants("ObFrameworkPackageVersion").Single().Value,
            Is.EqualTo("[1.2.3]"));
    }

    [Test]
    public void FreshGodotPackagesSupplyTheGeneratorOnFirstInit()
    {
        File.WriteAllText(At("project.godot"), "{}");
        var project = At("Example.csproj");
        File.WriteAllText(project, """<Project Sdk="Godot.NET.Sdk/4.7.2" />""");
        Init(EEngineKind.Godot, "1.0.0", skipPackages: false);
        var first = File.ReadAllText(project);
        var doc = XDocument.Parse(first);
        Assert.That(doc.Descendants("PackageReference").Select(x => (string?)x.Attribute("Include")),
            Is.EquivalentTo(new[] { "ObFramework", "ObFramework.Godot" }));
        Assert.That(doc.Descendants("Analyzer"), Is.Empty);
        Init(EEngineKind.Godot, "1.0.0", skipPackages: false);
        Assert.That(File.ReadAllText(project), Is.EqualTo(first));
    }

    [TestCase(EEngineKind.Godot)]
    [TestCase(EEngineKind.UnrealSharp)]
    public async Task PluginSettingsSurviveReinitialization(EEngineKind engine)
    {
        var unreal = engine == EEngineKind.UnrealSharp;
        File.WriteAllText(At(unreal ? "Example.uproject" : "project.godot"), "{}");
        var project = At(unreal ? "Script/ManagedExample/ManagedExample.csproj" : "Example.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(project)!);
        File.WriteAllText(project, unreal ? """<Project Sdk="Microsoft.NET.Sdk" />""" : """<Project Sdk="Godot.NET.Sdk/4.7.2" />""");

        Init(engine, "1.2.3");
        var ctx = PluginContext.Resolve(_root);
        Assert.That(File.Exists(ctx.GeneratedRegistryPath), Is.True);
        Assert.That(PluginConfig.Read(ctx)!.GetConfig("obf.random")["RandomSeed"], Is.EqualTo("Auto"));

        var cli = new CliModule();
        cli.Initialize();
        Assert.That(await cli.RunAsync(["plugin", "config", "set", "obf.random", "RandomSeed", "-17", "--project", _root]), Is.Zero);
        var configured = File.ReadAllText(ctx.PluginsIniPath);
        Assert.That(configured, Does.Contain("Config.RandomSeed=-17"));
        Init(engine, "1.2.3");
        Assert.That(File.ReadAllText(ctx.PluginsIniPath), Is.EqualTo(configured));
        Assert.That(XDocument.Load(project).Descendants("Import").Count(x =>
            ((string?)x.Attribute("Project"))?.EndsWith(PluginMsBuildIntegrator.PropsFileName) == true), Is.EqualTo(1));
        if (unreal)
            Assert.That(File.ReadAllText(ctx.MsBuildPropsPath), Does.Contain("Generated/GeneratedPluginRegistry.g.cs"));
        else
            Assert.That(File.ReadAllText(project), Does.Contain("ObFramework/Generated/GeneratedPluginRegistry.g.cs"));
    }

    private void Init(EEngineKind engine, string version, string? source = null, bool skipPackages = true)
    {
        var context = new InitContext(_root, engine, true, CancellationToken.None)
        {
            PackageVersion = version,
            HasExplicitPackageVersion = true,
            SkipPackages = skipPackages,
            Source = source
        };
        InitCliModule.CreatePipeline(engine).Execute(ref context);
    }

    private string At(string path) => Path.Combine(_root, path);
}
