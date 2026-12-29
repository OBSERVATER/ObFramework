using System.IO.Compression;
using ObFramework.Cli.Commands.Init;
using ObFramework.Cli.Unity;
using ObFramework.Utility.Enums;

namespace ObFramework.Test.Cli;

[TestFixture]
public sealed class GodotEditorDeploymentTests
{
    // Exercise the installer against a local release without a checkout of the editor repository.
    // The package build checks the actual Godot API calls and UI registry contract.
    internal const string Entry = "#if TOOLS\nclass ObfGodotEditor {}\n#endif\n";
    private const string Host = "#if TOOLS\nclass EditorStatusHost {}\n#endif\n";

    internal static void CacheRelease(string root)
    {
        var version = UnityPackageInstaller.DefaultVersion;
        var cache = Directory.CreateDirectory(Path.Combine(root, ".obf", "editor-packages"));
        using var zip = ZipFile.Open(Path.Combine(cache.FullName, $"ObFramework.Editor.Godot.{version}.zip"), ZipArchiveMode.Create);
        void Add(string path, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(path).Open());
            writer.Write(content);
        }
        Add("editor.json", $$"""{"engine":"Godot","version":"{{version}}"}""");
        Add("addons/obf/plugin.cfg", $"[plugin]\nversion=\"{version}\"\nscript=\"ObfGodotEditor.cs\"\n");
        Add("addons/obf/ObfGodotEditor.cs", Entry);
        Add("addons/obf/ObfEditorStatus.cs", Host);
        foreach (string type in new[] { "EditorNaming", "UIRegistryEmitter", "UIRegistryResolvedEntry", "UISetupPaths" })
            Add($"addons/obf/Core/{type}.cs", $"#if TOOLS\nclass {type} {{}}\n#endif\n");
        Add("obf-ui.example.json", "{}");
    }

    [Test]
    public void GameCopiesPluginDependenciesWhenInstalledAndRespectsExplicitSettings()
    {
        var project = Directory.CreateTempSubdirectory("obf-godot-copy-");
        try
        {
            var path = Path.Combine(project.FullName, "Game.csproj");
            File.WriteAllText(path, """<Project Sdk="Godot.NET.Sdk/4.7.2" />""");
            var context = new InitContext(project.FullName, EEngineKind.Godot, true, default)
                { SkipPackages = true, PackageVersion = "1.0.0", HasExplicitPackageVersion = true };
            var step = new GodotTestInitStep();
            step.Execute(ref context);
            Assert.That(File.ReadAllText(path), Does.Not.Contain("CopyLocalLockFileAssemblies"));

            context.SkipPackages = false;
            step.Execute(ref context);
            var initial = File.ReadAllText(path);
            step.Execute(ref context);
            Assert.That(File.ReadAllText(path), Is.EqualTo(initial));
            var setting = System.Xml.Linq.XDocument.Load(path).Descendants("CopyLocalLockFileAssemblies").Single();
            Assert.That(setting.Value, Is.EqualTo("true"));
            Assert.That((string?)setting.Attribute("Condition"), Is.EqualTo("'$(CopyLocalLockFileAssemblies)' == ''"));

            File.WriteAllText(path, """
                <Project Sdk="Godot.NET.Sdk/4.7.2">
                  <PropertyGroup><CopyLocalLockFileAssemblies>false</CopyLocalLockFileAssemblies></PropertyGroup>
                  <ItemGroup><PackageReference Include="ObFramework.Godot" Version="1.0.0"/></ItemGroup>
                </Project>
                """);
            context.SkipPackages = true;
            step.Execute(ref context);
            Assert.That(System.Xml.Linq.XDocument.Load(path).Descendants("CopyLocalLockFileAssemblies")
                .Select(e => e.Value), Is.EqualTo(new[] { "false", "true" }));
        }
        finally
        {
            project.Delete(true);
        }
    }

    [Test]
    public void UpgradeAddsStatusOnlyWhenConfiguredAndPreservesModifiedSources()
    {
        var project = Directory.CreateTempSubdirectory("obf-godot-deploy-");
        try
        {
            File.WriteAllText(Path.Combine(project.FullName, "project.godot"), "");
            CacheRelease(project.FullName);
            var context = new InitContext(project.FullName, EEngineKind.Godot, true, default) { SkipPackages = true };
            var step = new GodotEditorInitStep();
            var addon = Path.Combine(project.FullName, "addons", "obf");
            var host = Path.Combine(addon, "ObfEditorStatus.cs");
            var entry = Path.Combine(addon, "ObfGodotEditor.cs");
            var config = Path.Combine(addon, "plugin.cfg");
            var helper = Path.Combine(addon, "Core", "EditorNaming.cs");
            step.Execute(ref context);
            Assert.That(File.ReadAllText(entry), Does.Contain("#define OBF_NO_EDITOR_STATUS"));
            Assert.That(File.ReadAllText(host), Does.Not.Contain(Host));
            Assert.That(File.ReadAllText(helper), Does.Contain("#if TOOLS"));

            File.WriteAllText(Path.Combine(project.FullName, "Game.csproj"),
                """<Project Sdk="Godot.NET.Sdk/4.7.2"><ItemGroup><PackageReference Include="ObFramework.Godot" Version="1.0.0"/></ItemGroup></Project>""");
            step.Execute(ref context);
            var deployed = File.ReadAllText(entry);
            Assert.That(deployed, Does.Not.Contain("#define OBF_NO_EDITOR_STATUS").And.EndWith(Entry));
            Assert.That(File.ReadAllText(host), Does.EndWith(Host));
            step.Execute(ref context);
            Assert.That(File.ReadAllText(entry), Is.EqualTo(deployed));

            foreach (var file in new[] { entry, config, host, helper })
                File.AppendAllText(file, "// keep custom changes");
            context.SkipPackages = false;
            step.Execute(ref context);
            foreach (var file in new[] { entry, config, host, helper })
                Assert.That(File.ReadAllText(file), Does.EndWith("// keep custom changes"));
        }
        finally
        {
            project.Delete(true);
        }
    }
}
