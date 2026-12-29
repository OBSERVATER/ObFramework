using System.Diagnostics;
using System.Text.Json;
using ObFramework.Cli.Commands.Plugin;
using ObFramework.Core.Plugins;
using ObFramework.Core.Plugins.Ini;
using ObFramework.Plugins.Clock;
using ObFramework.Utility.Enums;

namespace ObFramework.Test.Core.Plugins.Import;

public sealed partial class BuiltinPluginManifestTests
{
    private string Distribution => Path.Combine(_workspace, "distribution");
    private string Staged(string path) => Path.Combine(Distribution, Path.GetRelativePath(_root, path));

    private static string WritePlugin(string folder, string id, string required, params string[] dependencies)
    {
        var dir = Directory.CreateDirectory(Path.Combine(folder, id)).FullName;
        File.WriteAllText(Path.Combine(dir, "manifest.json"),
            JsonSerializer.Serialize(new { id, required, entryType = "Game." + id, dependencies }));
        File.WriteAllText(Path.Combine(dir, id + ".cs"), $"// {id}");
        return dir;
    }

    private Dictionary<string, byte[]> Snapshot() =>
        Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).ToDictionary(x => x, File.ReadAllBytes);

    [TestCase("Editor")]
    [TestCase("Runtime")]
    public void MandatoryExternalCannotBeInstalledDisabledOrTurnedOff(string level)
    {
        var ctx = CreateProject(EEngineKind.Godot);
        var source = WritePlugin(_workspace, "Mandatory", level);
        var original = Snapshot();
        Assert.Throws<InvalidOperationException>(() => PluginInstaller.Add(ctx, source, installDisabled: true));
        Assert.That(Snapshot(), Is.EqualTo(original));
        PluginInstaller.Add(ctx, source);
        var installed = Snapshot();
        Assert.That(PluginCommand.Toggle(ctx, "Mandatory", false), Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(() => PluginInstaller.Remove(ctx, "Mandatory"));
        Assert.That(Snapshot(), Is.EqualTo(installed));
    }

    [TestCase(EEngineKind.Godot)]
    [TestCase(EEngineKind.Unity)]
    [TestCase(EEngineKind.UnrealSharp)]
    public void DistributionMirrorsOnlyTargetEntriesAndPreservesDevelopmentFiles(EEngineKind engine)
    {
        var ctx = CreateProject(engine);
        var editor = WritePlugin(ctx.ActivePluginsDir, "Inspector", "Editor");
        var runtime = WritePlugin(ctx.ActivePluginsDir, "Always", "Runtime");
        var optional = WritePlugin(ctx.ActivePluginsDir, "Extra", "Optional");
        WritePlugin(ctx.DisabledPluginsDir, "Disabled", "Optional");
        ctx.SetBuiltinEnabled("obf.clock", false);
        ctx.SetBuiltinEnabled("obf.communication", false);
        PluginConfig.Run(ctx, "set", ["obf.clock", "TickInterval", "0.025"]);
        var development = File.ReadAllText(ctx.GeneratedRegistryPath);
        Assert.That(development, Does.Contain("CommunicationPlugin()").And.Contain("new global::Game.Inspector()")
            .And.Not.Contain("runtime.IsEnabled(\"Inspector\")")
            .And.Contain("runtime.IsEnabled(\"Extra\")"));
        Assert.That(PluginConfig.Read(ctx)!.IsEnabled("Inspector"), Is.True);

        var original = Snapshot();
        PluginGenerator.GenerateDistribution(ctx, Distribution);
        Assert.That(Snapshot(), Is.EqualTo(original));
        var registry = File.ReadAllText(Staged(ctx.GeneratedRegistryPath));
        Assert.That(registry, Does.Not.Contain("CommunicationPlugin").And.Not.Contain("Inspector").And.Not.Contain("Disabled")
            .And.Contain("new global::Game.Always()").And.Not.Contain("runtime.IsEnabled(\"Always\")")
            .And.Contain("runtime.IsEnabled(\"Extra\")").And.Contain("ClockPlugin()"));
        var ini = new PluginIniRuntime(File.ReadAllText(Staged(ctx.PluginsIniPath)));
        Assert.That(ini.Entries.Select(x => x.Id), Does.Not.Contain("Inspector").And.Not.Contain("obf.communication"));
        Assert.That(ini.IsEnabled("obf.clock"), Is.True);
        Assert.That(ini.GetConfig("obf.clock")["TickInterval"], Is.EqualTo("0.025"));
        Assert.That(Directory.Exists(Staged(editor)), Is.False);
        Assert.That(File.Exists(Staged(Path.Combine(runtime, "Always.cs"))), Is.True);
        Assert.That(File.Exists(Staged(Path.Combine(optional, "Extra.cs"))), Is.True);
        if (engine != EEngineKind.Unity)
            Assert.That(File.ReadAllText(Staged(ctx.MsBuildPropsPath)), Does.Not.Contain("Inspector"));
    }


    [Test]
    public void DistributionFiltersEditorAndForeignAssembliesAndValidatesStagedDlls()
    {
        var ctx = CreateProject(EEngineKind.Godot);
        string AddDll(string folder, string id, string engine, string required)
        {
            var directory = Directory.CreateDirectory(Path.Combine(ctx.ActivePluginsDir, folder)).FullName;
            var assembly = folder + ".dll";
            File.WriteAllText(Path.Combine(directory, "manifest.json"), JsonSerializer.Serialize(new
            {
                id, engine, required, assembly, payloadType = "DLL", entryType = typeof(ClockPlugin).FullName
            }));
            var dll = Path.Combine(directory, assembly);
            File.Copy(typeof(ClockPlugin).Assembly.Location, dll);
            return dll;
        }

        var editor = AddDll("Inspector", "game.inspect", "Any", "Editor");
        var other = AddDll("Foreign", "game.logic", "Unity", "Runtime");
        var runtime = AddDll("Local", "game.logic", "Godot", "Runtime");
        PluginCommand.RunSync(ctx);
        var original = Snapshot();
        PluginGenerator.GenerateDistribution(ctx, Distribution);
        Assert.That(Snapshot(), Is.EqualTo(original));
        Assert.That(File.Exists(Staged(editor)), Is.False);
        Assert.That(File.Exists(Staged(other)), Is.False);
        Assert.That(File.ReadAllBytes(Staged(runtime)), Is.EqualTo(File.ReadAllBytes(runtime)));
        Assert.That(File.ReadAllText(Staged(ctx.MsBuildPropsPath)),
            Does.Contain("Local.dll").And.Not.Contain("Inspector.dll").And.Not.Contain("Foreign.dll"));

        File.WriteAllBytes(runtime, [1, 2, 3]);
        var beforeFailure = Snapshot();
        var failed = Path.Combine(_workspace, "incomplete");
        Assert.Throws<FormatException>(() => PluginGenerator.GenerateDistribution(ctx, failed));
        Assert.That(Snapshot(), Is.EqualTo(beforeFailure));
        Assert.That(Directory.EnumerateDirectories(_workspace, "incomplete*"), Is.Empty);
    }

    [TestCase("Runtime")]
    [TestCase("Optional")]
    public void DistributionRejectsTransitiveEditorDependencyBeforeWriting(string level)
    {
        var ctx = CreateProject(EEngineKind.Unity);
        WritePlugin(ctx.ActivePluginsDir, "Inspector", "Editor");
        WritePlugin(ctx.ActivePluginsDir, "Bridge", "Optional", "Inspector");
        WritePlugin(ctx.ActivePluginsDir, "App", level, "Bridge");
        PluginCommand.RunSync(ctx);
        var original = Snapshot();
        var error = Assert.Throws<InvalidOperationException>(() =>
            PluginGenerator.GenerateDistribution(ctx, Distribution));
        Assert.That(error!.Message, Does.Contain("App -> Bridge -> Inspector"));
        Assert.That(Snapshot(), Is.EqualTo(original));
        Assert.That(Directory.Exists(Distribution) && Directory.EnumerateFileSystemEntries(Distribution).Any(), Is.False);
    }

    [Test]
    public void DistributionCannotOverwriteDevelopmentProject()
    {
        var ctx = CreateProject(EEngineKind.Godot);
        PluginCommand.RunSync(ctx);
        var original = Snapshot();
        foreach (var path in new[] { _root, Path.Combine(_root, "build") })
            Assert.Throws<InvalidOperationException>(() => PluginGenerator.GenerateDistribution(ctx, path));
        Assert.That(Snapshot(), Is.EqualTo(original));
    }

    [Test]
    public async Task PublishedRegistryIgnoresEditorOptInAndRuntimeOptOut()
    {
        var ctx = CreateProject(EEngineKind.Godot);
        foreach (var manifest in PluginCatalog.LoadBuiltinManifests().Where(x => x.Required == PluginRequirement.Optional))
            ctx.SetBuiltinEnabled(manifest.Id, false);
        var editor = WritePlugin(ctx.ActivePluginsDir, "Inspector", "Editor");
        File.WriteAllText(Path.Combine(editor, "Inspector.cs"), "#error Editor source in distribution");
        PluginCommand.RunSync(ctx);
        PluginGenerator.GenerateDistribution(ctx, Distribution);

        File.WriteAllText(Path.Combine(Distribution, "Player.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>
                <OutputType>Exe</OutputType>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="ObFramework" HintPath="{typeof(IPlugin).Assembly.Location}" />
                <Reference Include="ObFramework.Plugins.Core" HintPath="{typeof(ClockPlugin).Assembly.Location}" />
              </ItemGroup>
              <Import Project=".obf/ObFramework.Plugins.g.props" />
            </Project>
            """);
        File.WriteAllText(Path.Combine(Distribution, "Program.cs"), """
            using ObFramework.Core.Plugins.Ini;
            using ObFramework.Generated;
            using ObFramework.Plugins.Clock;
            var ini = new PluginIniRuntime("[Plugin:obf.communication]\nEnabled=true\n[Plugin:Inspector]\nEnabled=true\n[Plugin:obf.clock]\nEnabled=false");
            var plugins = GeneratedPluginRegistry.CreatePlugins(ini);
            return plugins is [ClockPlugin] ? 0 : 1;
            """);
        await Dotnet("publish -c Release -o ../player --nologo -p:NuGetAudit=false");
        await Dotnet("../player/Player.dll");

        async Task Dotnet(string args)
        {
            using var process = Process.Start(new ProcessStartInfo("dotnet", args)
            {
                WorkingDirectory = Distribution,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            })!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.That(process.ExitCode, Is.Zero, $"dotnet {args}\n{await stdout}\n{await stderr}");
        }
    }
}
