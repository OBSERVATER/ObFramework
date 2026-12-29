using ObFramework.Cli.Deployment;

namespace ObFramework.Test.Cli;

[TestFixture]
public sealed class UnityAnalyzerDeploymentTests
{
    [TestCase(true)]
    [TestCase(false)]
    public void MigratesOnlyTheAnalyzersAndKeepsLegacyEditorFiles(bool remove)
    {
        var root = Directory.CreateTempSubdirectory("obf-analyzers-");
        try
        {
            string At(string path) => Path.Combine(root.FullName, path);
            var plan = DeploymentManifest.LoadEmbeddedPlan();
            var source = EmbeddedDeployableFileSource.CreateDefault();
            var deployer = new UnityEditorDeployer(source, plan);
            var analyzer = plan.Files[0].Target;
            const string editor = "Assets/ObFramework/Editor/ObfUiSetup.cs";
            var legacy = At(DeploymentManifest.DefaultOwnedManifestPath);
            var current = At(DeploymentManifest.AnalyzerManifestPath);
            var files = new[] { editor, analyzer }.Select(path => new OwnedDeploymentFile(path, DeploymentHash.ComputeSha256("previous"))).ToArray();
            foreach (var file in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(At(file.Path))!);
                File.WriteAllText(At(file.Path), "previous");
            }
            var original = OwnedDeploymentManifest.ForFiles(files).ToJson();
            File.WriteAllText(legacy, original);
            var dryRun = new DeploymentOptions { DryRun = true };
            if (remove) deployer.Remove(root.FullName, dryRun);
            else deployer.Deploy(root.FullName, dryRun);
            Assert.That(File.Exists(current), Is.False);
            Assert.That(File.ReadAllText(legacy), Is.EqualTo(original));
            Assert.That(File.ReadAllText(At(analyzer)), Is.EqualTo("previous"));

            if (remove)
                deployer.Remove(root.FullName);
            else
            {
                File.WriteAllText(At(analyzer), "modified");
                Assert.Throws<DeploymentException>(() => deployer.Deploy(root.FullName));
                Assert.That(File.ReadAllText(legacy), Is.EqualTo(original));
                Assert.That(File.ReadAllText(At(analyzer)), Is.EqualTo("modified"));
                File.WriteAllText(At(analyzer), "previous");
                deployer.Deploy(root.FullName);
                var owned = OwnedDeploymentManifest.TryLoad(current)!;
                Assert.That(owned.Files.Select(x => x.Path), Is.EquivalentTo(plan.Files.Select(x => x.Target)));
                Assert.That(owned.Files, Has.Count.EqualTo(4));
                Assert.That(owned.Files.All(x => x.Path.StartsWith("Assets/ObFramework/Analyzers/")), Is.True);
                Assert.That(deployer.Deploy(root.FullName).Changes.All(x => x.Change == DeploymentChangeKind.Unchanged), Is.True);
                deployer.Remove(root.FullName);
            }

            Assert.That(File.Exists(At(analyzer)), Is.False);
            Assert.That(File.Exists(current), Is.False);
            Assert.That(File.ReadAllText(At(editor)), Is.EqualTo("previous"));
            Assert.That(OwnedDeploymentManifest.TryLoad(legacy)!.Files.Single().Path, Is.EqualTo(editor));
        }
        finally { root.Delete(true); }
    }
}
