using ObFramework.Cli.Commands.Init;
using ObFramework.Utility.Enums;

namespace ObFramework.Test.Cli;

[TestFixture]
public sealed class GodotEditorDeploymentTests
{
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
            var context = new InitContext(project.FullName, EEngineKind.Godot, true, default) { SkipPackages = true };
            var step = new GodotEditorInitStep();
            var addon = Path.Combine(project.FullName, "addons", "obf");
            var host = Path.Combine(addon, "ObfEditorStatus.cs");
            var entry = Path.Combine(addon, "ObfGodotEditor.cs");
            var config = Path.Combine(addon, "plugin.cfg");
            var helper = Path.Combine(addon, "Core", "EditorGenerationResult.cs");
            step.Execute(ref context);
            Assert.That(File.ReadAllText(entry), Does.Contain("#define OBF_NO_EDITOR_STATUS"));
            Assert.That(File.ReadAllText(host), Does.Not.Contain("CommunicationServer"));
            Assert.That(File.ReadAllText(helper), Does.Contain("#if TOOLS"));

            File.WriteAllText(Path.Combine(project.FullName, "Game.csproj"),
                """<Project Sdk="Godot.NET.Sdk/4.7.2"><ItemGroup><PackageReference Include="ObFramework.Godot" Version="1.0.0"/></ItemGroup></Project>""");
            step.Execute(ref context);
            var deployed = File.ReadAllText(entry);
            Assert.That(deployed, Does.Not.Contain("#define OBF_NO_EDITOR_STATUS").And.Contain("ISerializationListener")
                .And.Contain("IsPlayingScene()").And.Contain("EditorStatusHost"));
            Assert.That(File.ReadAllText(host), Does.Contain("CommunicationServer"));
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
