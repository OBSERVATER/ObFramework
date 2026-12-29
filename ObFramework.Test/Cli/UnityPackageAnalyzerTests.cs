using ObFramework.Cli.Commands;
using ObFramework.Cli.Deployment;
using ObFramework.Cli.Unity;

namespace ObFramework.Test.Cli;

[TestFixture]
public sealed class UnityPackageAnalyzerTests
{
    private string _root = null!;
    private const string Local = "Assets/ObFramework/Analyzers/ObFramework.Generator.dll";
    private const string Package = "ObFramework.Generator.dll";

    private string At(string path) => Path.Combine(_root, path);
    private int Deploy(bool dryRun = false) => new UnityCommand().Execute(null!,
        new UnityCommand.Settings { Project = _root, DryRun = dryRun }, default);

    [SetUp]
    public void Create()
    {
        _root = Directory.CreateTempSubdirectory("obf analyzers ").FullName;
        Directory.CreateDirectory(At("Assets"));
        Directory.CreateDirectory(At("ProjectSettings"));
        File.WriteAllText(At("ProjectSettings/ProjectVersion.txt"), "m_EditorVersion: 2022.3.58f1");
        Assert.That(Deploy(), Is.Zero);
    }

    [TearDown]
    public void Cleanup() => Directory.Delete(_root, true);

    private string Restore(bool upm = false)
    {
        if (upm)
        {
            Directory.CreateDirectory(At("Packages/nuget-packages"));
            File.WriteAllText(At("Packages/nuget-packages/NuGet.config"), "<configuration/>");
        }
        var layout = new NuGetLayout(_root);
        var version = UnityPackageInstaller.DefaultVersion;
        File.WriteAllText(layout.Packages, $"<packages><package id='ObFramework' version='{version}'/><package id='ObFramework.Unity' version='{version}'/></packages>");
        string Copy(string id, string name)
        {
            var path = Path.Combine(layout.Repository, $"{id}.{version}", "analyzers/dotnet/cs", name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(At("Assets/ObFramework/Analyzers/" + name), path);
            File.WriteAllText(path + ".meta", "labels:\n- RoslynAnalyzer\n");
            return path;
        }
        Copy("ObFramework.Unity", "ObFramework.Generator.Unity.dll");
        return Copy("ObFramework", Package);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RestoredPackagesReplaceOnlyOwnedFallbacks(bool upm)
    {
        var package = Restore(upm);
        Assert.That(Deploy(true), Is.Zero);
        Assert.That(File.Exists(At(Local)), Is.True);
        Assert.That(Deploy(), Is.Zero);
        Assert.That(Deploy(), Is.Zero);
        Assert.That(File.Exists(At(Local)), Is.False);
        Assert.That(File.Exists(At(Local + ".meta")), Is.False);
        Assert.That(File.Exists(At(DeploymentManifest.AnalyzerManifestPath)), Is.False);
        Assert.That(File.Exists(package), Is.True);
        Assert.That(UnityDoctor.Check(_root).Single(x => x.Id == "OBD040").Status, Is.EqualTo("pass"));
        File.Copy(package, At("Assets/" + Package));
        Assert.That(UnityDoctor.Check(_root).Single(x => x.Id == "OBD050").Status, Is.EqualTo("fail"));
    }

    [Test]
    public void ExternalRepositoryDoesNotReplaceUnityAssets()
    {
        File.WriteAllText(At("Assets/NuGet.config"),
            "<configuration><config><add key='repositoryPath' value='../External'/></config></configuration>");
        var package = Restore();
        Assert.That(Deploy(), Is.Zero);
        Assert.That(File.Exists(At(Local)), Is.True);
        Assert.That(File.Exists(package), Is.True);
    }

    [Test]
    public void RemoveLeavesPackageGeneratorsAndTheirLabelsAlone()
    {
        var package = Restore();
        Assert.That(Deploy(), Is.Zero);
        var settings = new UnityCommand.Settings { Project = _root, Action = "remove" };
        Assert.That(new UnityCommand().Execute(null!, settings, default), Is.Zero);
        Assert.That(File.Exists(package), Is.True);
        Assert.That(File.Exists(package + ".meta"), Is.True);
    }

    [TestCase("modified")]
    [TestCase("unowned")]
    [TestCase("incomplete")]
    [TestCase("label")]
    [TestCase("binary")]
    public void ConflictsLeaveFallbackIntact(string conflict)
    {
        var package = Restore();
        switch (conflict)
        {
            case "modified": File.AppendAllText(At(Local + ".meta"), "user"); break;
            case "unowned": File.Delete(At(DeploymentManifest.AnalyzerManifestPath)); break;
            case "incomplete": File.Delete(package); break;
            case "label": File.WriteAllText(package + ".meta", "labels: []"); break;
            case "binary": File.AppendAllText(package, "changed"); break;
        }
        var meta = File.ReadAllText(At(Local + ".meta"));
        Assert.That(Deploy(), Is.EqualTo(1));
        if (conflict is "incomplete" or "label" or "binary")
            Assert.That(UnityDoctor.Check(_root).Single(x => x.Id == "OBD040").Status, Is.EqualTo("fail"));
        Assert.That(File.Exists(At(Local)), Is.True);
        Assert.That(File.ReadAllText(At(Local + ".meta")), Is.EqualTo(meta));
    }
}
