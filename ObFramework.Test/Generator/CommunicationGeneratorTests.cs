using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ObFramework.Generator.Integrated.Communication;
using ObFramework.Plugins.Communication;

namespace ObFramework.Test.Generator;

[TestFixture]
public sealed class CommunicationGeneratorTests
{
    private const string Protocol = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using MessagePack;
        using ObFramework.Plugins.Communication;

        [MessagePackObject]
        public sealed class Notice : IMessage
        {
            public const string Id = "app.notice";
            [IgnoreMember] public string MessageId => Id;
            [Key(0)] public int Value { get; set; }
        }
        [MessagePackObject]
        public sealed class Read : IRequest<Reply>
        {
            public const string Id = "app.read";
            [IgnoreMember] public string MessageId => Id;
        }
        [MessagePackObject]
        public sealed class Reply : IMessage
        {
            public const string Id = "app.reply";
            [IgnoreMember] public string MessageId => Id;
            [Key(0)] public int Value { get; set; }
        }
        """;

    private static readonly MetadataReference[] References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Append(typeof(CommunicationHandlers).Assembly.Location)
        .Append(typeof(MessagePack.MessagePackObjectAttribute).Assembly.Location)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray();

    private static (Compilation Compilation, ImmutableArray<Diagnostic> Diagnostics) Compile(string source)
    {
        var options = new CSharpParseOptions(LanguageVersion.CSharp9);
        var compilation = CSharpCompilation.Create("CommunicationSample_" + Guid.NewGuid().ToString("N"),
            new[] { CSharpSyntaxTree.ParseText(Protocol + "\n" + source, options) },
            References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var driver = CSharpGeneratorDriver.Create(
            new[] { new CommunicationGenerator().AsSourceGenerator() }, parseOptions: options);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var result, out var diagnostics);
        return (result, diagnostics);
    }

    [Test]
    public async Task RegisterAllBindsConcreteMethodsToEachHandlerInstance()
    {
        var (compilation, diagnostics) = Compile("""
            internal sealed class Writer
            {
                public int Value;
                [MessageHandler] public void Write(Notice notice) => Value = notice.Value;
            }

            internal sealed class Reader
            {
                public Writer Source;
                [MessageHandler]
                internal ValueTask<Reply> Get(Read read, CancellationToken token)
                {
                    token.ThrowIfCancellationRequested();
                    return new ValueTask<Reply>(new Reply { Value = Source.Value });
                }
            }

            public static class Exercise
            {
                public static async Task<int> Run(int port)
                {
                    var first = new Writer();
                    var second = new Writer();
                    var routes = new CommunicationHandlers();
                    ObFramework.Generated.CommunicationRegistry.RegisterAll(routes, new Reader { Source = first }, first);
                    ObFramework.Generated.CommunicationRegistry.RegisterAll(new CommunicationHandlers(), new Reader { Source = second }, second);
                    using var server = new CommunicationServer(port, routes);
                    using var client = new CommunicationConnection(port);
                    await client.Send(new Notice { Value = 17 });
                    var value = await client.Call<Read, Reply>(new Read());
                    return value.Value - second.Value;
                }
            }
            """);
        Assert.That(diagnostics, Is.Empty);
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.That(emit.Success, Is.True, string.Join("\n", emit.Diagnostics));
        var method = Assembly.Load(stream.ToArray()).GetType("Exercise")!.GetMethod("Run")!;
        using var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        Assert.That(await (Task<int>)method.Invoke(null, new object[] { port })!, Is.EqualTo(17));
    }

    [TestCase("Task", "Task.CompletedTask", "Reply", "new Reply()")]
    [TestCase("ValueTask", "default", "Task<Reply>", "Task.FromResult(new Reply())")]
    public void StaticHandlersCompileWithoutServiceInstances(string sendType, string send, string resultType, string result)
    {
        var (compilation, diagnostics) = Compile($$"""
            public static class Handlers
            {
                [MessageHandler] public static {{sendType}} @event(Notice notice, CancellationToken ct) => {{send}};
                [MessageHandler] public static {{resultType}} Fetch(Read read) => {{result}};
                public static void Bind(CommunicationHandlers routes) =>
                    ObFramework.Generated.CommunicationRegistry.RegisterAll(routes);
            }
            """);
        Assert.That(diagnostics, Is.Empty);
        Assert.That(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
        var generated = compilation.SyntaxTrees.Single(t => t.FilePath.EndsWith("CommunicationRegistry.g.cs")).ToString();
        Assert.That(generated, Does.Contain("handlers.On<global::Notice>(")
            .And.Contain("handlers.On<global::Read, global::Reply>(").And.Not.Contain("Reflection"));
    }

    [Test]
    public void InvalidAttributeTargetRemainsACompilerDiagnostic()
    {
        var (compilation, diagnostics) = Compile("public class Owner { [MessageHandler] public int Value; }");
        Assert.That(diagnostics, Is.Empty);
        Assert.That(compilation.GetDiagnostics().Select(d => d.Id), Does.Contain("CS0592"));
    }

    [TestCase("private void Go(Notice n) {}", "OBF150")]
    [TestCase("public void Go<T>(Notice n) {}", "OBF150")]
    [TestCase("public void Go() {}", "OBF151")]
    [TestCase("public void Go(ref Notice n) {}", "OBF151")]
    [TestCase("public void Go(Notice n, int notToken) {}", "OBF151")]
    [TestCase("public void Go(Notice n, CancellationToken ct, int extra) {}", "OBF151")]
    [TestCase("public void Go(string s) {}", "OBF152")]
    [TestCase("public void Go(BadId m) {}", "OBF152")]
    [TestCase("public async void Go(Notice n) { await Task.Yield(); }", "OBF153")]
    [TestCase("public int Go(Notice n) => 0;", "OBF153")]
    [TestCase("public Task Go(Read r) => Task.CompletedTask;", "OBF153")]
    [TestCase("public Notice Go(Read r) => new Notice();", "OBF153")]
    [TestCase("public void Go(Notice n) {} public void Go() {}", "OBF154")]
    [TestCase("public Reply Go(Ambiguous m) => new Reply();", "OBF154")]
    [TestCase("public void Go(Notice n) {} [MessageHandler] public void Other(Notice n) {}", "OBF155")]
    [TestCase("public void Go(Notice n) {} [MessageHandler] public void Other(Alias n) {}", "OBF155")]
    public void InvalidHandlerReportsSourceDiagnosticWithoutPartialOutput(string body, string id)
    {
        var (compilation, diagnostics) = Compile($$"""
            public sealed class BadId : IMessage { public string MessageId => "id"; }
            public sealed class Alias : IMessage { public const string Id = Notice.Id; public string MessageId => Id; }
            public sealed class Ambiguous : IRequest<Reply>, IRequest<Notice>
            {
                public const string Id = "app.ambiguous";
                public string MessageId => Id;
            }
            public class Owner { [MessageHandler] {{body}} }
            """);
        Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { id }));
        Assert.That(diagnostics.Single().Location.IsInSource, Is.True);
        Assert.That(compilation.SyntaxTrees.Count(), Is.EqualTo(1));
    }
}
