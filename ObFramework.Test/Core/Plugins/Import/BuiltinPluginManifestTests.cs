using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ObFramework.Test.Boundaries;
using System.Reflection;
using System.Text.Json;
using ObFramework.Cli.Commands.Config;
using ObFramework.Cli.Commands.Plugin;
using ObFramework.Core;
using ObFramework.Core.Plugins;
using ObFramework.Core.Plugins.Ini;
using ObFramework.Plugins.Clock;
using ObFramework.Plugins.Resource;
using ObFramework.Plugins.UI;
using ObFramework.Utility.Enums;

namespace ObFramework.Test.Core.Plugins.Import;

/// <summary>
/// Guards the official plugin manifests that the CLI embeds and the per-engine scan pipeline that
/// turns them into plugins.ini and GeneratedPluginRegistry.g.cs.
/// </summary>
[TestFixture]
public sealed partial class BuiltinPluginManifestTests
{
    private string _workspace = null!;
    private string _root => Path.Combine(_workspace, "game");

    [SetUp]
    public void SetUp()
    {
        _workspace = Path.Combine(Path.GetTempPath(), "obf_builtin_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_workspace))
            Directory.Delete(_workspace, recursive: true);
    }

    [Test]
    public void EmbeddedManifests_ParseStrictly_WithUniqueResourceNames()
    {
        var manifests = PluginCatalog.LoadBuiltinManifests();

        Assert.That(manifests, Has.Count.EqualTo(11), "The CLI must embed every Plugins/**/manifest.json.");
        Assert.That(manifests.Single(x => x.Id == "obf.communication").Required, Is.EqualTo(PluginRequirement.Editor));
        var names = typeof(PluginCatalog).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(PluginCatalog.BuiltinManifestsResourcePrefix, StringComparison.Ordinal) &&
                           name.EndsWith(PluginCatalog.ManifestFileName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.That(names, Is.Unique);

        // Same logical id is allowed across engines, but never twice for one engine.
        var duplicates = manifests
            .GroupBy(m => (m.Id, m.Engine))
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        Assert.That(duplicates, Is.Empty);

        Assert.That(manifests.Any(m => m.Id == "obf.clock" && m.Required == PluginRequirement.Runtime), Is.True, "obf.clock must be a required core plugin.");
    }

    [Test]
    public void SourceManifestsAreEmbeddedWithoutChanges()
    {
        var assembly = typeof(PluginCatalog).Assembly;
        var actual = assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(PluginCatalog.BuiltinManifestsResourcePrefix, StringComparison.Ordinal)
                && n.EndsWith(PluginCatalog.ManifestFileName, StringComparison.OrdinalIgnoreCase))
            .Select(name =>
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            });
        var expected = Directory.EnumerateFiles(Path.Combine(ProjectBoundaryTests.Root, "Plugins"),
            PluginCatalog.ManifestFileName, SearchOption.AllDirectories)
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or ".godot"))
            .Select(File.ReadAllText);
        Assert.That(actual, Is.EquivalentTo(expected));
    }

    [TestCase(EEngineKind.Unity)]
    [TestCase(EEngineKind.Godot)]
    [TestCase(EEngineKind.UnrealSharp)]
    public void EngineEntriesExposeConcreteParameterlessPlugins(EEngineKind engine)
    {
        // Resolve declarations against the real plugin base classes. Native method bodies need
        // their SDKs, but entry-point inheritance and constructor signatures do not.
        var references = new[] { typeof(object), typeof(IPlugin), typeof(ClockPlugin) }
            .Select(t => t.Assembly.Location).Append(Assembly.Load("System.Runtime").Location)
            .Append(Assembly.Load("netstandard").Location).Distinct()
            .Select(path => MetadataReference.CreateFromFile(path));
        var trees = ProjectBoundaryTests.Sources(Path.Combine("Plugins", engine.ToString()))
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Contains("Integrations"))
            .Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file));
        var compilation = CSharpCompilation.Create("ObFramework.Plugins." + engine, trees, references);
        var contract = compilation.GetTypeByMetadataName(typeof(IPlugin).FullName!);
        Assert.That(contract, Is.Not.Null);
        foreach (var manifest in PluginCatalog.LoadBuiltinManifests().Where(m => m.Engine == engine))
        {
            var type = compilation.Assembly.GetTypeByMetadataName(manifest.EntryType);
            Assert.That(type, Is.Not.Null, manifest.EntryType);
            Assert.That(type!.DeclaredAccessibility, Is.EqualTo(Accessibility.Public), manifest.EntryType);
            Assert.That(type.TypeKind == TypeKind.Class && !type.IsAbstract && type.Arity == 0, Is.True, manifest.EntryType);
            Assert.That(type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, contract)), Is.True, manifest.EntryType);
            Assert.That(type.InstanceConstructors.Any(c => c.DeclaredAccessibility == Accessibility.Public &&
                c.Parameters.IsEmpty), Is.True, manifest.EntryType);
        }
    }

    [Test]
    public void EngineNeutralEntryTypes_HavePublicParameterlessConstructors()
    {
        var pluginAssembly = typeof(ClockPlugin).Assembly;

        foreach (var manifest in PluginCatalog.LoadBuiltinManifests().Where(m => m.Engine == EEngineKind.Any))
        {
            var type = pluginAssembly.GetType(manifest.EntryType, throwOnError: false);
            Assert.That(type, Is.Not.Null, $"'{manifest.EntryType}' ({manifest.Id}) must live in ObFramework.Plugins.Core.");
            Assert.That(type!.IsPublic && type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters, Is.True, manifest.Id);
            Assert.That(type.GetConstructor(Type.EmptyTypes), Is.Not.Null,
                $"'{manifest.Id}' entryType needs a public parameterless constructor for the generated registry.");
            Assert.That(typeof(IPlugin).IsAssignableFrom(type), Is.True, manifest.Id);
        }
    }

    [Test]
    public void SharedImplementationsAreAbstractAndHaveOnlyEngineEntries()
    {
        var manifests = PluginCatalog.LoadBuiltinManifests();
        foreach (var (id, implementation, engines) in new[]
        {
            ("obf.ui", typeof(AUIPlugin), new[] { EEngineKind.Unity, EEngineKind.Godot }),
            ("obf.resource", typeof(AResourcePlugin), new[] { EEngineKind.Godot, EEngineKind.UnrealSharp })
        })
        {
            Assert.That(implementation.IsAbstract, Is.True);
            Assert.That(manifests.Select(m => m.EntryType), Does.Not.Contain(implementation.FullName));
            Assert.That(manifests.Where(m => m.Id == id).Select(m => m.Engine), Is.EquivalentTo(engines));
        }
    }

    [Test]
    public void CoreClockAndDiagnostics_AreConfigurable()
    {
        var assembly = typeof(ObFramework.Plugins.Diagnostics.DiagnosticsPlugin).Assembly;
        Assert.That(typeof(IPluginCanConfig).IsAssignableFrom(
            assembly.GetType("ObFramework.Plugins.Clock.ClockPlugin")), Is.True);
        Assert.That(typeof(IPluginCanConfig).IsAssignableFrom(
            assembly.GetType("ObFramework.Plugins.Diagnostics.DiagnosticsPlugin")), Is.True);
    }

    [TestCase(EEngineKind.Unity)]
    [TestCase(EEngineKind.Godot)]
    [TestCase(EEngineKind.UnrealSharp)]
    public void EachEngine_ScansSortsAndGeneratesWithoutDuplicates(EEngineKind engine)
    {
        var ctx = CreateProject(engine);
        var items = PluginCatalog.Scan(ctx, includeIncompatible: false);

        Assert.That(items.All(x => x.IsCompatible), Is.True);
        Assert.That(items.Select(x => x.Manifest.Id), Is.Unique);
        var ordered = PluginGraph.SortEnabled(items);
        Assert.That(ordered.All(x => x.IsEnabled), Is.True);
        var started = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in ordered)
        {
            foreach (var dependency in item.Manifest.Dependencies)
                Assert.That(started.Contains(dependency.Trim()), Is.True,
                    $"{engine} must start {dependency} before {item.Manifest.Id}");
            Assert.That(started.Add(item.Manifest.Id), Is.True, item.Manifest.Id);
        }
        Assert.That(started, Is.EquivalentTo(items.Where(i => i.IsEnabled).Select(i => i.Manifest.Id)));

        var ini = PluginGenerator.BuildIni(items, ordered, existingIni: null);
        Assert.That(ini, Does.Contain("[Plugin:obf.clock]"));
        Assert.That(ini, Does.Contain("Config.TickInterval="));

        var registry = PluginGenerator.BuildRegistry(ordered, items);
        Assert.That(registry, Does.Contain("new global::ObFramework.Plugins.Clock.ClockPlugin()"));
        Assert.That(registry, Does.Not.Contain("if (runtime.IsEnabled(\"obf.clock\"))"),
            "Required core plugins must be registered unconditionally.");
        Assert.That(registry, Does.Contain("EnsureDependencies(runtime);"));

        switch (engine)
        {
            case EEngineKind.Unity:
                Assert.That(registry, Does.Contain("ObFramework.Plugins.Unity.UI.UnityUIPlugin"));
                Assert.That(items.Any(x => x.Manifest.Id == "obf.resource"), Is.False);
                break;
            case EEngineKind.Godot:
                Assert.That(registry, Does.Contain("ObFramework.Plugins.Godot.UI.GodotUIPlugin"));
                Assert.That(registry, Does.Contain("ObFramework.Plugins.Godot.Resource.GodotResourcePlugin"));
                Assert.That(registry,
                    Does.Contain("if (runtime.IsEnabled(\"obf.ui\") && !runtime.IsEnabled(\"obf.resource\"))"));
                break;
            case EEngineKind.UnrealSharp:
                Assert.That(registry, Does.Contain("ObFramework.Plugins.UnrealSharp.Resource.UnrealResourcePlugin"));
                Assert.That(items.Any(x => x.Manifest.Id == "obf.ui"), Is.False);
                break;
        }
    }

    [Test]
    public void AllEngines_CanBeListedTogether_WithPerEngineDedupeKeys()
    {
        var ctx = CreateProject(EEngineKind.Unity);
        var items = PluginCatalog.Scan(ctx, includeIncompatible: true);

        Assert.That(items.Any(x => x.Manifest.Id == "obf.ui" && x.Manifest.Engine == EEngineKind.Unity), Is.True);
        Assert.That(items.Any(x => x.Manifest.Id == "obf.ui" && x.Manifest.Engine == EEngineKind.Godot), Is.True);
        Assert.That(items.Count(x => x.Manifest.Id == "obf.resource"), Is.EqualTo(2));
    }

    [Test]
    public void RequiredPlugin_CannotBeDisabled_AndStaysRegistered()
    {
        var ctx = CreateProject(EEngineKind.Godot);

        ctx.SetBuiltinEnabled("obf.clock", false);
        var afterManualDisable = PluginCatalog.Scan(ctx, includeIncompatible: false)
            .Single(x => x.Manifest.Id == "obf.clock");
        Assert.That(afterManualDisable.Manifest.Required, Is.EqualTo(PluginRequirement.Runtime));
        Assert.That(afterManualDisable.IsEnabled, Is.True, "Required plugins ignore the disabledBuiltins list.");

        // Clear the manual entry so the assertion only observes what the command wrote.
        ctx.SetBuiltinEnabled("obf.clock", true);
        int exit = PluginCommand.Toggle(ctx, "obf.clock", enable: false);
        Assert.That(exit, Is.EqualTo(1), "ob plugin disable obf.clock must fail.");
        Assert.That(ctx.GetDisabledBuiltins(), Does.Not.Contain("obf.clock"));

        // BuildIni keeps a required plugin enabled even if an item was reported disabled.
        var manifest = afterManualDisable.Manifest;
        var forcedDisabled = new PluginItem(manifest, IsBuiltin: true, IsEnabled: false, IsCompatible: true, null, "test");
        var ini = PluginGenerator.BuildIni(new[] { forcedDisabled }, new[] { forcedDisabled }, existingIni: null);
        Assert.That(ini, Does.Contain("[Plugin:obf.clock]"));
        Assert.That(ini, Does.Contain("Enabled=true"));
    }

    [Test]
    public void DependencyPrecheck_IsGeneratedForOrdinaryDependencies()
    {
        var dep = new PluginManifest { Id = "obf.dep", EntryType = "Fake.Dep", Engine = EEngineKind.Any };
        var dependent = new PluginManifest
        {
            Id = "obf.dependent",
            EntryType = "Fake.Dependent",
            Engine = EEngineKind.Any,
            Dependencies = new[] { "obf.dep" }
        };
        var items = new[]
        {
            new PluginItem(dep, true, true, true, null, "test"),
            new PluginItem(dependent, true, true, true, null, "test")
        };

        string registry = PluginGenerator.BuildRegistry(items, items);
        Assert.That(registry, Does.Contain("var missing = new List<string>();"));
        Assert.That(registry,
            Does.Contain("if (runtime.IsEnabled(\"obf.dependent\") && !runtime.IsEnabled(\"obf.dep\"))"));
        Assert.That(registry, Does.Contain("missing.Add(\"obf.dependent -> obf.dep\");"));
    }

    [TestCase(EEngineKind.Unity, "obf.ui", "CacheCapacity", "32")]
    [TestCase(EEngineKind.Godot, "obf.diagnostics", "MinLevel", "Warning")]
    [TestCase(EEngineKind.UnrealSharp, "obf.save", "Storage", "Platform")]
    [TestCase(EEngineKind.Godot, "obf.clock", "TickInterval", "0.025")]
    [TestCase(EEngineKind.Unity, "obf.random", "RandomSeed", "-123")]
    public void ConfigEditsSurviveSyncAndResetOnlyDeclaredValues(EEngineKind engine, string id, string key, string value)
    {
        var ctx = CreateProject(engine);
        var fallback = PluginCatalog.Scan(ctx).Single(x => x.Manifest.Id == id).Manifest.DefaultConfigs[key];
        PluginConfig.Run(ctx, "list", [id]);
        PluginConfig.Run(ctx, "get", [id, key]);
        Assert.That(File.Exists(ctx.PluginsIniPath), Is.False);
        PluginConfig.Run(ctx, "set", [id.ToUpperInvariant(), key.ToLowerInvariant(), value]);
        File.AppendAllText(ctx.PluginsIniPath, "\nConfig.Extra=owned\n");
        PluginCommand.RunSync(ctx);
        Assert.That(PluginConfig.Read(ctx)!.GetConfig(id)[key], Is.EqualTo(value));
        Assert.That(File.ReadAllText(ctx.GeneratedRegistryPath), Does.Contain($"runtime.Configure(\"{id}\""));
        PluginConfig.Run(ctx, "reset", [id, key]);
        Assert.That(PluginConfig.Read(ctx)!.GetConfig(id)[key], Is.EqualTo(fallback));
        Assert.That(File.ReadAllText(ctx.PluginsIniPath), Does.Contain("Config.Extra=owned"));
    }

    [TestCase("obf.clock", "TickInterval", "NaN")]
    [TestCase("obf.clock", "TickInterval", "1e80")]
    [TestCase("obf.save", "Storage", "Cloud")]
    [TestCase("obf.save", "Version", "-1")]
    [TestCase("obf.save", "Directory", "a\nEnabled=false")]
    [TestCase("obf.ui", "CacheCapacity", "0")]
    [TestCase("obf.random", "RandomSeed", "2147483648")]
    [TestCase("obf.diagnostics", "MinLevel", "Info")]
    public void InvalidEditsLeaveGeneratedFilesUntouched(string id, string key, string invalid)
    {
        var ctx = CreateProject(EEngineKind.Unity);
        PluginCommand.RunSync(ctx);
        var ini = File.ReadAllText(ctx.PluginsIniPath);
        Assert.Throws<FormatException>(() => PluginConfig.Run(ctx, "set", [id, key, invalid]));
        Assert.That(File.ReadAllText(ctx.PluginsIniPath), Is.EqualTo(ini));
    }

    [Test]
    public void ConfigRespectsEngineAndDisabledStateAndRepairsInvalidIni()
    {
        var ctx = CreateProject(EEngineKind.UnrealSharp);
        Assert.Throws<ArgumentException>(() => PluginConfig.Run(ctx, "list", ["obf.ui"]));
        Assert.Throws<ArgumentException>(() => PluginConfig.Run(ctx, "set", ["obf.save", "Typo", "1"]));
        PluginCommand.Toggle(ctx, "obf.save", false);
        PluginConfig.Run(ctx, "set", ["obf.save", "Directory", "Game Saves"]);
        Assert.That(PluginConfig.Read(ctx)!.IsEnabled("obf.save"), Is.False);
        File.WriteAllText(ctx.PluginsIniPath, File.ReadAllText(ctx.PluginsIniPath).Replace("Config.Version=1", "Config.Version=0"));
        Assert.Throws<FormatException>(() => PluginCommand.RunSync(ctx));
        Assert.Throws<FormatException>(() => PluginCommand.Toggle(ctx, "obf.save", true));
        PluginConfig.Run(ctx, "reset", ["obf.save"]);
        var ini = PluginConfig.Read(ctx)!;
        Assert.That(ini.IsEnabled("obf.save"), Is.False);
        Assert.That(ini.GetConfig("obf.save")["Directory"], Is.EqualTo("Saves"));
        Assert.That(ini.GetConfig("obf.save")["Version"], Is.EqualTo("1"));
    }

    [Test]
    public void ExternalConfigRulesValidateDefaultsAndPreserveFreeText()
    {
        const string json = """
            {"id":"game.custom","entryType":"Game.Custom",
             "defaultConfigs":{"Count":"3","Label":"Game"},
             "configRules":{"count":"positive-int"}}
            """;
        var ctx = CreateProject(EEngineKind.Godot);
        var dir = Directory.CreateDirectory(Path.Combine(ctx.ActivePluginsDir, "game.custom"));
        File.WriteAllText(Path.Combine(dir.FullName, "manifest.json"), json);
        PluginConfig.Run(ctx, "set", ["game.custom", "Label", "My Game"]);
        Assert.That(PluginConfig.Read(ctx)!.GetConfig("game.custom")["Label"], Is.EqualTo("My Game"));
        Assert.Throws<FormatException>(() => PluginConfig.Run(ctx, "set", ["game.custom", "Count", "0"]));
        Assert.Throws<FormatException>(() => PluginCatalog.ParseManifest(json.Replace("3", "0"), "bad default"));
        Assert.Throws<FormatException>(() => PluginCatalog.ParseManifest(json.Replace("positive-int", "invalid"), "bad rule"));
        Assert.Throws<FormatException>(() => PluginCatalog.ParseManifest(json.Replace("count", "unknown"), "missing key"));
    }

    [Test]
    public void ExternalEntriesShareTheEngineFilterAndOnlyTheCompatibleEntryIsRemoved()
    {
        var ctx = CreateProject(EEngineKind.Unity);
        foreach (var engine in new[] { "Godot", "Unity" })
        {
            var directory = Directory.CreateDirectory(Path.Combine(ctx.ActivePluginsDir, engine));
            File.WriteAllText(Path.Combine(directory.FullName, "manifest.json"),
                $$"""{"id":"game.ui","engine":"{{engine}}","entryType":"Game.{{engine}}UI"}""");
        }
        Assert.That(PluginCatalog.Scan(ctx).Single(x => x.Manifest.Id == "game.ui").Manifest.Engine,
            Is.EqualTo(EEngineKind.Unity));
        Assert.That(PluginCatalog.Scan(ctx, true).Count(x => x.Manifest.Id == "game.ui"), Is.EqualTo(2));
        PluginInstaller.Remove(ctx, "game.ui");
        Assert.That(Directory.Exists(Path.Combine(ctx.ActivePluginsDir, "Godot")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(ctx.ActivePluginsDir, "Unity")), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void AnyAndEngineSpecificEntriesCannotBothClaimTheSameId(bool includeAll)
    {
        var ctx = CreateProject(EEngineKind.Unity);
        var directory = Directory.CreateDirectory(Path.Combine(ctx.ActivePluginsDir, "custom"));
        File.WriteAllText(Path.Combine(directory.FullName, "manifest.json"),
            """{"id":"OBF.UI","engine":"Any","entryType":"Game.Custom"}""");
        Assert.Throws<InvalidOperationException>(() => PluginCatalog.Scan(ctx, includeAll));
    }

    [Test]
    public void OnlyCompatibleDependentsBlockDisableAndRemoval()
    {
        var ctx = CreateProject(EEngineKind.Unity);
        foreach (var engine in new[] { "Any", "Unity", "Godot" })
        {
            var dir = Directory.CreateDirectory(Path.Combine(ctx.ActivePluginsDir, engine));
            File.WriteAllText(Path.Combine(dir.FullName, "manifest.json"), engine == "Any"
                ? """{"id":"game.provider","engine":"Any","entryType":"Game.Provider"}"""
                : $$"""{"id":"game.consumer","engine":"{{engine}}","entryType":"Game.Consumer","dependencies":["game.provider"]}""");
        }
        Assert.That(PluginCommand.Toggle(ctx, "game.provider", false), Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(() => PluginInstaller.Remove(ctx, "game.provider"));
        Assert.That(PluginCommand.Toggle(ctx, "game.consumer", false), Is.Zero);
        Assert.That(PluginCommand.Toggle(ctx, "game.provider", false), Is.Zero);
        Assert.That(PluginCommand.Toggle(ctx, "game.consumer", true), Is.EqualTo(1));
        PluginInstaller.Remove(ctx, "game.provider");
        Assert.That(PluginCatalog.Scan(ctx).Any(x => x.Manifest.Id == "game.provider"), Is.False);
        Assert.That(Directory.Exists(Path.Combine(ctx.ActivePluginsDir, "Godot")), Is.True);
    }

    [Test]
    public void GodotUiRequiresResourceBeforeEnableAndUntilDisabled()
    {
        var ctx = CreateProject(EEngineKind.Godot);
        Assert.That(PluginCommand.Toggle(ctx, "obf.resource", false), Is.EqualTo(1));
        Assert.That(PluginCommand.Toggle(ctx, "obf.ui", false), Is.Zero);
        Assert.That(PluginCommand.Toggle(ctx, "obf.resource", false), Is.Zero);
        Assert.That(PluginCommand.Toggle(ctx, "obf.ui", true), Is.EqualTo(1));
    }

    private PluginContext CreateProject(EEngineKind engine)
    {
        if (engine == EEngineKind.Unity)
            Directory.CreateDirectory(Path.Combine(_root, "ProjectSettings"));
        if (engine == EEngineKind.Godot)
            File.WriteAllText(Path.Combine(_root, "project.godot"), string.Empty);
        if (engine == EEngineKind.UnrealSharp)
            File.WriteAllText(Path.Combine(_root, "Game.uproject"), "{}");

        if (engine == EEngineKind.Unity)
            File.WriteAllText(Path.Combine(_root, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 2022.3.0f1");

        string rootJson = JsonSerializer.Serialize(Path.GetFullPath(_root));
        File.WriteAllText(Path.Combine(_root, SetupJsonDocument.DefaultFileName), $$"""
            {
              "root": {{rootJson}},
              "modules": {
                "plugins": {
                  "disabledBuiltins": []
                }
              }
            }
            """);

        return PluginContext.Resolve(explicitProject: _root);
    }
}
