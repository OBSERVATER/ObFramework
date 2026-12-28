using System.Diagnostics;
using System.Text.Json;
using ObFramework.Cli.Commands.Config;
using ObFramework.Cli.Commands.Plugin;
using ObFramework.Core;
using ObFramework.Core.Plugins;
using ObFramework.Core.Plugins.Ini;
using ObFramework.Utility.Enums;

namespace ObFramework.Test.Core.Plugins.Import;

[TestFixture]
public sealed class PluginDllEndToEndTests
{
    private string _workspaceRoot = null!;
    private string _compiledDllPath = null!;

    [OneTimeSetUp]
    public void BuildFakePluginDllOnce()
    {
        _workspaceRoot = Path.Combine(Path.GetTempPath(), "obf_dll_e2e_" + Guid.NewGuid().ToString("N"));
        string dllProjDir = Path.Combine(_workspaceRoot, "FakeDllSource");
        Directory.CreateDirectory(dllProjDir);

        string obCoreDll = typeof(IPlugin).Assembly.Location;

        File.WriteAllText(Path.Combine(dllProjDir, "FakeDllPlugin.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="ObFramework">
                  <HintPath>{obCoreDll}</HintPath>
                  <Private>false</Private>
                </Reference>
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(dllProjDir, "SampleDllPlugin.cs"), """
            using System.Threading;
            using System.Threading.Tasks;
            using ObFramework.Core;
            using ObFramework.Core.Plugins;

            namespace FakeExternal;

            public sealed class SampleDllPlugin : IPlugin
            {
                public Task InitAsync(IPluginContext plugins, CancellationToken ct) => Task.CompletedTask;
                public Task StopAsync(IPluginContext plugins) => Task.CompletedTask;
            }
            """);

        RunDotnetBuild(dllProjDir);
        _compiledDllPath = Path.Combine(dllProjDir, "bin", "Debug", "net8.0", "FakeDllPlugin.dll");
        Assert.That(File.Exists(_compiledDllPath), Is.True, "Fake plugin DLL failed to produce.");
    }

    [OneTimeTearDown]
    public void CleanUp()
    {
        if (Directory.Exists(_workspaceRoot))
            Directory.Delete(_workspaceRoot, recursive: true);
    }

    [Test]
    public void DllValidator_AcceptsValidDll_AndRejectsInvalidOrMissingEntryType()
    {
        string dir = Path.Combine(_workspaceRoot, "val_case");
        Directory.CreateDirectory(dir);
        File.Copy(_compiledDllPath, Path.Combine(dir, "FakeDllPlugin.dll"), overwrite: true);

        var validManifest = new PluginManifest
        {
            SchemaVersion = 1,
            Id = "ext.dll",
            PayloadType = EPayloadType.DLL,
            Engine = EEngineKind.Godot,
            EntryType = "FakeExternal.SampleDllPlugin",
            Assembly = "FakeDllPlugin.dll"
        };

        Assert.DoesNotThrow(() => PluginDllValidator.ValidateInDirectory(dir, validManifest));

        validManifest.EntryType = "FakeExternal.DoesNotExist";
        Assert.That(() => PluginDllValidator.ValidateInDirectory(dir, validManifest), Throws.TypeOf<FormatException>());

        File.WriteAllBytes(Path.Combine(dir, "Broken.dll"), [0x01, 0x02, 0x03, 0x04]);
        validManifest.EntryType = "FakeExternal.SampleDllPlugin";
        validManifest.Assembly = "Broken.dll";
        Assert.That(() => PluginDllValidator.ValidateInDirectory(dir, validManifest), Throws.TypeOf<FormatException>());
    }

    [Test]
    public void GeneratedRegistryAndProps_CompileCleanly_WhenDllEnabledAndDisabled()
    {
        string hostRoot = Path.Combine(_workspaceRoot, "FakeGodotHost");
        Directory.CreateDirectory(hostRoot);

        string obCoreDll = typeof(IPlugin).Assembly.Location;
        File.WriteAllText(Path.Combine(hostRoot, "HostGame.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="ObFramework">
                  <HintPath>{obCoreDll}</HintPath>
                </Reference>
              </ItemGroup>
            </Project>
            """);

        PluginMsBuildIntegrator.EnsureProjectImports(hostRoot, EEngineKind.Godot);

        File.WriteAllText(Path.Combine(hostRoot, "project.godot"), string.Empty);
        string hostRootJson = JsonSerializer.Serialize(Path.GetFullPath(hostRoot));
        File.WriteAllText(
            Path.Combine(hostRoot, SetupJsonDocument.DefaultFileName),
            $$"""
            {
              "root": {{hostRootJson}},
              "modules": {
                "plugins": {
                  "disabledBuiltins": []
                }
              }
            }
            """);

        var ctx = PluginContext.Resolve(explicitProject: hostRoot);
        string activePluginDir = Path.Combine(ctx.ActivePluginsDir, "ext.dll");
        Directory.CreateDirectory(activePluginDir);
        File.Copy(_compiledDllPath, Path.Combine(activePluginDir, "FakeDllPlugin.dll"));
        File.WriteAllText(Path.Combine(activePluginDir, "manifest.json"), """
            {
              "schemaVersion": 1,
              "id": "ext.dll",
              "payloadType": "DLL",
              "engine": "Godot",
              "entryType": "FakeExternal.SampleDllPlugin",
              "assembly": "FakeDllPlugin.dll"
            }
            """);

        var enabledScan = PluginCatalog.Scan(ctx, includeIncompatible: false, builtinOverride: []);
        var enabledOrder = PluginGraph.SortEnabled(enabledScan);
        PluginGenerator.GenerateAll(ctx, enabledScan, enabledOrder);

        RunDotnetBuild(hostRoot);

        string disabledPluginDir = Path.Combine(ctx.DisabledPluginsDir, "ext.dll");
        Directory.CreateDirectory(ctx.DisabledPluginsDir);
        Directory.Move(activePluginDir, disabledPluginDir);
        File.WriteAllText(Path.Combine(disabledPluginDir, "ShouldNotCompile.cs"), "THIS IS BROKEN C# SYNTAX;");

        var disabledScan = PluginCatalog.Scan(ctx, includeIncompatible: false, builtinOverride: []);
        var disabledOrder = PluginGraph.SortEnabled(disabledScan);
        PluginGenerator.GenerateAll(ctx, disabledScan, disabledOrder);

        Assert.That(File.ReadAllText(ctx.MsBuildPropsPath), Does.Not.Contain("FakeDllPlugin.dll"));
        RunDotnetBuild(hostRoot);
    }

    private static void RunDotnetBuild(string workingDir)
    {
        var psi = new ProcessStartInfo("dotnet", "build --nologo -v minimal")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";

        using var proc = Process.Start(psi)!;
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();

        Assert.That(proc.ExitCode, Is.EqualTo(0), $"dotnet build failed in {workingDir}:\n{stdout}\n{stderr}");
    }
}