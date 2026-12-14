using System.Text.Json;
using ObFramework.Cli.Commands.Config;
using ObFramework.Cli.Commands.Plugin;
using ObFramework.Core;
using ObFramework.Core.Plugins.Ini;
using ObFramework.Utility.Enums;

namespace ObFramework.Test.Core.Plugins.Import;

[TestFixture]
public sealed class PluginCliPipelineIntegrationTests
{
    private string _tempRoot = null!;

    [SetUp]
    public void SetUp()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "obf_cli_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Test]
    public void Pipeline_FiltersEngine_SortsTopologically_AndPreservesManualIniEdits()
    {
        var ctx = CreateGodotFixture(_tempRoot);
        var fakeBuiltins = new[]
        {
            CreateManifest("obf.base", EEngineKind.Any, "Fake.BasePlugin", loadOrder: 100),
            CreateManifest("obf.unityonly", EEngineKind.Unity, "Fake.UnityPlugin", loadOrder: 50),
            CreateManifest(
                "obf.diag",
                EEngineKind.Any,
                "Fake.DiagPlugin",
                loadOrder: 10,
                deps: ["obf.base"],
                defaults: new Dictionary<string, string>
                {
                    ["MinLevel"] = "Info",
                    ["MaxFileCount"] = "5"
                })
        };

        string extDir = Path.Combine(ctx.ActivePluginsDir, "ext.gameplay");
        Directory.CreateDirectory(extDir);
        File.WriteAllText(Path.Combine(extDir, "manifest.json"), """
            {
              "schemaVersion": 1,
              "id": "ext.gameplay",
              "payloadType": "SourceCode",
              "engine": "Godot",
              "entryType": "Fake.GameplayPlugin",
              "dependencies": ["obf.diag"],
              "loadOrder": 1,
              "defaultConfigs": { "Difficulty": "Normal" }
            }
            """);

        var scanned = PluginCatalog.Scan(ctx, includeIncompatible: false, builtinOverride: fakeBuiltins);
        var ordered = PluginGraph.SortEnabled(scanned);
        PluginGenerator.GenerateAll(ctx, scanned, ordered);

        Assert.That(scanned.Any(x => x.Manifest.Id == "obf.unityonly"), Is.False);
        Assert.That(
            ordered.Select(x => x.Manifest.Id).ToArray(),
            Is.EqualTo(["obf.base", "obf.diag", "ext.gameplay"]));

        string generatedCs = File.ReadAllText(ctx.GeneratedRegistryPath);
        Assert.That(generatedCs, Does.Contain("new global::Fake.BasePlugin()"));
        Assert.That(generatedCs, Does.Contain("new global::Fake.DiagPlugin()"));
        Assert.That(generatedCs, Does.Contain("new global::Fake.GameplayPlugin()"));

        string iniText = File.ReadAllText(ctx.PluginsIniPath)
            .Replace("Config.MinLevel=Info", "Config.MinLevel=Warning")
            .Replace("Config.Difficulty=Normal", "Config.Difficulty=Hard");
        File.WriteAllText(ctx.PluginsIniPath, iniText);

        PluginGenerator.GenerateAll(ctx, scanned, ordered);

        string mergedIni = File.ReadAllText(ctx.PluginsIniPath);
        Assert.That(mergedIni, Does.Contain("Config.MinLevel=Warning"));
        Assert.That(mergedIni, Does.Contain("Config.MaxFileCount=5"));
        Assert.That(mergedIni, Does.Contain("Config.Difficulty=Hard"));
    }

    [Test]
    public void Graph_ThrowsOnCircularDependency()
    {
        var ctx = CreateGodotFixture(_tempRoot);
        var cyclicBuiltins = new[]
        {
            CreateManifest("obf.a", EEngineKind.Any, "Fake.A", deps: ["obf.b"]),
            CreateManifest("obf.b", EEngineKind.Any, "Fake.B", deps: ["obf.a"])
        };

        var scanned = PluginCatalog.Scan(ctx, includeIncompatible: false, builtinOverride: cyclicBuiltins);
        Assert.That(() => PluginGraph.SortEnabled(scanned), Throws.Exception);
    }

    [Test]
    public void MsBuildIntegrator_InjectsGodotImportIdempotently()
    {
        string csprojPath = Path.Combine(_tempRoot, "Game.csproj");
        File.WriteAllText(csprojPath, """
            <Project Sdk="Godot.NET.Sdk/4.3.0">
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """);

        var firstModified = PluginMsBuildIntegrator.EnsureProjectImports(_tempRoot, EEngineKind.Godot);
        string afterFirst = File.ReadAllText(csprojPath);
        var secondModified = PluginMsBuildIntegrator.EnsureProjectImports(_tempRoot, EEngineKind.Godot);
        string afterSecond = File.ReadAllText(csprojPath);

        Assert.That(firstModified, Is.EqualTo([csprojPath]));
        Assert.That(afterFirst, Does.Contain("ObFramework.Plugins.g.props"));
        Assert.That(secondModified, Is.Empty);
        Assert.That(afterSecond, Is.EqualTo(afterFirst));
    }

    private static PluginContext CreateGodotFixture(string root)
    {
        File.WriteAllText(Path.Combine(root, "project.godot"), string.Empty);

        string rootJson = JsonSerializer.Serialize(Path.GetFullPath(root));
        string setupPath = Path.Combine(root, SetupJsonDocument.DefaultFileName);
        File.WriteAllText(setupPath, $$"""
            {
              "root": {{rootJson}},
              "modules": {
                "plugins": {
                  "disabledBuiltins": []
                }
              }
            }
            """);

        return PluginContext.Resolve(explicitProject: root);
    }

    private static PluginManifest CreateManifest(
        string id,
        EEngineKind engine,
        string entryType,
        int loadOrder = 100,
        string[]? deps = null,
        Dictionary<string, string>? defaults = null) => new()
    {
        SchemaVersion = 1,
        Id = id,
        PayloadType = EPayloadType.SourceCode,
        Engine = engine,
        EntryType = entryType,
        Dependencies = deps ?? [],
        LoadOrder = loadOrder,
        DefaultConfigs = defaults ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    };
}