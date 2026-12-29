using System.IO.Compression;
using ObFramework.Cli.Commands.Init;
using ObFramework.Cli.Deployment;
using ObFramework.Utility.Enums;

namespace ObFramework.Test.Cli;

[TestFixture]
public sealed class EditorPackageInstallerTests
{
    private const string Package = "Packages/com.obframework.editor/";
    private const string Menu = "Editor/ObfUiMenus.cs";
    private const string Plan = "Assets/ObFramework/obf-deploy.json";
    private const string Legacy = "Assets/ObFramework/Editor/ObfUiMenus.cs";
    private string _root = null!;

    [SetUp]
    public void Create() => _root = Directory.CreateTempSubdirectory("obf release ").FullName;

    [TearDown]
    public void Cleanup() => Directory.Delete(_root, true);

    private string At(string name) => Path.Combine(_root, name);

    private void Write(string name, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(name))!);
        File.WriteAllText(At(name), text);
    }

    private string Release(string version = "1.0.0", string? extra = null)
    {
        var path = At(version + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, string text)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
        Add("editor.json", $$"""{"engine":"Unity","version":"{{version}}"}""");
        Add(Package + "package.json", $$"""{"name":"com.obframework.editor","version":"{{version}}"}""");
        Add(Package + "Editor/ObFramework.Adapter.Unity.Editor.asmdef", """{"includePlatforms":["Editor"]}""");
        Add(Package + Menu, "// " + version);
        Add(Package + "Editor/ObfEditorStatus.cs", "// status");
        Add(Package + "Editor/ObfUnityStatus.cs", "// Unity");
        foreach (var type in new[] { "EditorNaming", "UIRegistryEmitter", "UIRegistryResolvedEntry", "UISetupPaths" })
            Add(Package + "Editor/Core/" + type + ".cs", "// shared");
        if (extra != null) Add(extra, "// invalid");
        return path;
    }

    private string Run(string action, string? archive = null, string version = "1.0.0") =>
        EditorPackageInstaller.Run(_root, EEngineKind.Unity, action, version, archive, true);

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public void UnityInitPreservesReadmeAndWorksWithoutValidationScript(bool readme, bool cached)
    {
        Directory.CreateDirectory(At("Assets"));
        Write("ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 2022.3.58f1");
        Write("Packages/manifest.json", """{"dependencies":{}}""");
        const string guide = "Assets/ObFramework/README.md";
        if (readme) Write(guide, "user notes");
        if (cached)
        {
            Directory.CreateDirectory(At(".obf/editor-packages"));
            File.Move(Release(), At(".obf/editor-packages/ObFramework.Editor.Unity.1.0.0.zip"));
        }

        var settings = new InitCommand.Settings
        {
            Root = _root, Engine = "Unity", SkipPackages = true, SkipDownload = true,
            NonInteractive = true, PackageVersion = "1.0.0"
        };
        for (int i = 0; i < 2; i++)
        {
            Assert.That(new InitCommand().Execute(null!, settings, default), Is.Zero);
            Assert.That(File.Exists(At(guide)), Is.EqualTo(readme));
            if (readme) Assert.That(File.ReadAllText(At(guide)), Is.EqualTo("user notes"));
            Assert.That(File.Exists(At("Assets/ObFramework/Generated/GeneratedPluginRegistry.g.cs")), Is.True);
            Assert.That(File.Exists(At(Package + Menu)), Is.EqualTo(cached));
            Assert.That(File.Exists(At(".obf/editor-Unity.json")), Is.EqualTo(cached));
            Assert.That(File.Exists(At("Assets/ObFramework/Analyzers/ObFramework.Generator.dll")), Is.True);
        }
    }

    private void LegacyInstall()
    {
        Write(Legacy, "old");
        Write(Plan, OwnedDeploymentManifest.ForFiles([
            new(Legacy, DeploymentHash.ComputeSha256("old")),
            new("Assets/ObFramework/Analyzers/ObFramework.Generator.dll", "unchanged")
        ]).ToJson());
    }

    [Test]
    public void SafeUpgradePreservesAnalyzerRecordAndUserFiles()
    {
        LegacyInstall();
        Write("Assets/ObFramework/Editor/Game.cs", "// user");
        string release = Release();
        Run("install", release);
        Assert.That(File.Exists(At(Legacy)), Is.False);
        Assert.That(OwnedDeploymentManifest.TryLoad(At(Plan))!.Files.Single().Sha256, Is.EqualTo("unchanged"));
        Assert.That(File.ReadAllText(At("Assets/ObFramework/Editor/Game.cs")), Is.EqualTo("// user"));
        var time = File.GetLastWriteTimeUtc(At(Package + Menu));
        Run("install", release);
        Assert.That(File.GetLastWriteTimeUtc(At(Package + Menu)), Is.EqualTo(time));
        Run("update", Release("1.1.0"), "1.1.0");
        Assert.That(Run("list"), Does.Contain("1.1.0"));
        Write(Package + Menu, "// user");
        Assert.Throws<DeploymentException>(() => Run("update", release));
        Assert.That(Run("uninstall"), Does.Contain("Kept modified"));
        Assert.That(File.ReadAllText(At(Package + Menu)), Is.EqualTo("// user"));
        Assert.That(File.Exists(At(Package + "package.json")), Is.False);
    }

    [Test]
    public void UnavailableOrConflictingReleaseLeavesCurrentEditorIntact()
    {
        LegacyInstall();
        Write(Legacy, "edited");
        Assert.That(Run("init"), Does.Contain("unchanged"));
        var archive = Release();
        Assert.Throws<DeploymentException>(() => Run("install", archive));
        Assert.That(File.ReadAllText(At(Legacy)), Is.EqualTo("edited"));
        Assert.That(File.Exists(At(Package + Menu)), Is.False);
    }

    [Test]
    public void LateWriteFailureRestoresLegacyFilesAndReceipt()
    {
        LegacyInstall();
        var manifest = File.ReadAllText(At(Plan));
        Directory.CreateDirectory(At(Package + Menu));
        var archive = Release();
        Assert.That(() => Run("install", archive), Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
        Assert.That(File.ReadAllText(At(Plan)), Is.EqualTo(manifest));
        Assert.That(File.ReadAllText(At(Legacy)), Is.EqualTo("old"));
        Assert.That(File.Exists(At(Package + "package.json")), Is.False);
        Assert.That(File.Exists(At(".obf/editor-Unity.json")), Is.False);
    }

    [Test]
    public void CleanUninstallRemovesOnlyTheEmbeddedPackage()
    {
        Write("Packages/manifest.json", "{}");
        Run("install", Release());
        Run("uninstall");
        Assert.That(Directory.Exists(At(Package)), Is.False);
        Assert.That(File.ReadAllText(At("Packages/manifest.json")), Is.EqualTo("{}"));
    }

    [TestCase(Package + "../Game.cs")]
    [TestCase("Assets/Business.cs")]
    [TestCase(Package + "Editor/obfuimenus.cs")]
    [TestCase(Package + "Analyzers/duplicate.dll")]
    public void RejectsInvalidReleaseBeforeWriting(string extra)
    {
        var path = Release(extra: extra);
        Assert.Throws<DeploymentException>(() => Run("install", path));
        Assert.That(Directory.Exists(At(Package)), Is.False);
    }

    [Test]
    public void GodotMigratesOnlyVerifiedLegacyScriptsAndPreservesExample()
    {
        GodotEditorDeploymentTests.CacheRelease(_root);
        const string source = "// old\n";
        const string helper = "addons/obf/Core/EditorDiagnostic.cs";
        Write(helper, "// ObFramework Godot deployment SHA256 " + DeploymentHash.ComputeSha256(source) + "\n" + source);
        Write("obf-ui.example.json", "user");
        EditorPackageInstaller.Run(_root, EEngineKind.Godot, "install");
        Assert.That(File.Exists(At(helper)), Is.False);
        EditorPackageInstaller.Run(_root, EEngineKind.Godot, "uninstall");
        Assert.That(File.ReadAllText(At("obf-ui.example.json")), Is.EqualTo("user"));
    }
}
