using ObFramework.Cli.Commands.Proto;
using ObFramework.Cli.Core;

namespace ObFramework.Test.Cli;

[TestFixture]
public sealed class ProtoCommandTests
{
    private string _root = null!;
    private string Input => Path.Combine(_root, "protocols");
    private string Output => Path.Combine(_root, "generated");

    [SetUp]
    public void Create()
    {
        _root = Directory.CreateTempSubdirectory("ob proto ").FullName;
        Directory.CreateDirectory(Input);
    }

    [TearDown]
    public void Cleanup() => Directory.Delete(_root, recursive: true);

    private static async Task<int> Run(params string[] options)
    {
        var module = new CliModule();
        module.Initialize();
        return await module.RunAsync(["proto", "generate", .. options]);
    }

    private Task<int> Generate(params string[] extra) =>
        Run(["--input", Input, "--output", Output, .. extra]);

    private Dictionary<string, byte[]> Snapshot() =>
        Directory.EnumerateFiles(Output, "*", SearchOption.AllDirectories).ToDictionary(x => x, File.ReadAllBytes);

    [Test]
    public async Task OfflineCompilerUsesImportsAndGeneratesOnlyOwnedContracts()
    {
        var nested = Directory.CreateDirectory(Path.Combine(Input, "nested"));
        var external = Directory.CreateDirectory(Path.Combine(_root, "imports")).FullName;
        var other = Directory.CreateDirectory(Path.Combine(_root, "other")).FullName;
        File.WriteAllText(Path.Combine(external, "point.proto"), """
            syntax = "proto3"; package shared; message Point { int32 x = 1; }
            """);
        File.WriteAllText(Path.Combine(other, "value.proto"), """
            syntax = "proto3"; package shared; message Value { int32 y = 1; }
            """);
        File.WriteAllText(Path.Combine(nested.FullName, "sample.proto"), """
            syntax = "proto3";
            package game;
            import "point.proto";
            import "value.proto";
            import "editor.proto";
            import "obframework/options.proto";
            message Request {
              option (obframework.stable_id) = "game.fixed";
              shared.Point point = 1;
              reserved 2;
              shared.Value value = 70000;
            }
            service Probe { rpc Status(Request) returns (obframework.editor.StatusReply); }
            """);

        var compiler = Protoc.Find(null);
        Assert.That(File.Exists(compiler), Is.True);
        string[] flags = ["--import", external, "--import", other, "--protoc", compiler];
        Assert.That(await Generate(flags), Is.Zero);
        var file = Directory.EnumerateFiles(Output, "*.cs", SearchOption.AllDirectories).Single();
        Assert.That(file, Is.EqualTo(Path.Combine(Output, "nested", "sample.g.cs")));
        Assert.That(File.ReadAllText(file), Does.Contain("game.fixed").And.Contain("ProbeClient")
            .And.Contain("Shared.Point").And.Contain("Shared.Value").And.Contain("Editor.StatusReply")
            .And.Contain("Key(\"70000\")").And.Not.Contain("Google.Protobuf"));
        File.SetLastWriteTimeUtc(file, DateTime.UnixEpoch);
        var written = File.GetLastWriteTimeUtc(file);
        Assert.That(await Generate(flags), Is.Zero);
        Assert.That(File.GetLastWriteTimeUtc(file), Is.EqualTo(written));
        var original = Snapshot();
        Assert.That(await Run("--builtin", "--output", Output), Is.Not.Zero);
        Assert.That(Snapshot(), Is.EqualTo(original));
        var builtin = Path.Combine(_root, "builtin");
        Assert.That(await Run("--builtin", "--output", builtin), Is.Zero);
        Assert.That(File.ReadAllText(Path.Combine(builtin, "editor.g.cs")), Does.Contain("EditorClient"));
    }

    [Test]
    public async Task CompilationAndModelErrorsKeepPriorOutputAndRejectModifiedFiles()
    {
        var file = Path.Combine(Input, "a.proto");
        const string valid = "syntax = \"proto3\"; package game; message Example {}";
        File.WriteAllText(file, valid);
        Assert.That(await Generate(), Is.Zero);
        var original = Snapshot();
        Assert.That(await Generate("--protoc", Path.Combine(_root, "missing")), Is.Not.Zero);
        Assert.That(Snapshot(), Is.EqualTo(original));
        foreach (var invalid in new[]
        {
            "syntax = \"proto3\"; message Invalid {",
            valid + " enum Unsupported { ZERO = 0; }",
            """
            syntax="proto3"; import "obframework/options.proto";
            message Fake { option (obframework.stable_id)="obframework.editor.StatusRequest"; }
            """
        })
        {
            File.WriteAllText(file, invalid);
            Assert.That(await Generate(), Is.Not.Zero);
            Assert.That(Snapshot(), Is.EqualTo(original));
        }

        File.WriteAllText(file, valid);
        var generated = Path.Combine(Output, "a.g.cs");
        File.AppendAllText(generated, "// hand edited");
        var modified = Snapshot();
        Assert.That(await Generate(), Is.Not.Zero);
        Assert.That(Snapshot(), Is.EqualTo(modified));
    }

    [Test]
    public async Task OutputOwnershipAndRemovedInputs()
    {
        var file = Path.Combine(Input, "old.proto");
        File.WriteAllText(file, "syntax=\"proto3\"; message Old {}");
        Directory.CreateDirectory(Output);
        var owned = Path.Combine(Output, "User.cs");
        File.WriteAllText(owned, "class User {}");
        Assert.That(await Generate(), Is.Not.Zero);
        Assert.That(File.ReadAllText(owned), Is.EqualTo("class User {}"));
        File.Move(owned, Path.Combine(_root, "User.cs"));
        Assert.That(await Generate(), Is.Zero);
        File.Move(file, Path.Combine(Input, "new.proto"));
        Assert.That(await Generate(), Is.Zero);
        Assert.That(File.Exists(Path.Combine(Output, "old.g.cs")), Is.False);
        Assert.That(File.Exists(Path.Combine(Output, "new.g.cs")), Is.True);
        File.WriteAllText(owned, "class User {}");
        var before = Snapshot();
        Assert.That(await Generate(), Is.Not.Zero);
        Assert.That(Snapshot(), Is.EqualTo(before));
    }
}
