using Google.Protobuf;
using Google.Protobuf.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ObFramework.Cli.Commands.Proto;
using FieldType = Google.Protobuf.Reflection.FieldDescriptorProto.Types.Type;
using Label = Google.Protobuf.Reflection.FieldDescriptorProto.Types.Label;

namespace ObFramework.Test.Cli;

[TestFixture]
public sealed class ProtoModelTests
{
    private static FileDescriptorProto FileOf(params string[] names)
    {
        var file = new FileDescriptorProto
        {
            Name = "game/quest.proto", Syntax = "proto3", Package = "game.quest",
            Options = new Google.Protobuf.Reflection.FileOptions { CsharpNamespace = "Game.Quest" }
        };
        foreach (var name in names) file.MessageType.Add(new DescriptorProto { Name = name });
        return file;
    }

    private static MessageOptions StableId(string id)
    {
        using var data = new MemoryStream();
        using (var writer = new CodedOutputStream(data, leaveOpen: true))
        {
            writer.WriteTag(50001, WireFormat.WireType.LengthDelimited);
            writer.WriteString(id);
        }
        return MessageOptions.Parser.ParseFrom(data.ToArray());
    }

    private static string Generate(FileDescriptorProto file, params FileDescriptorProto[] imports)
    {
        var set = new FileDescriptorSet { File = { file } };
        set.File.AddRange(imports);
        return ProtoEmitter.Generate(set, [file.Name]).Single().Value;
    }

    [Test]
    public void UsesStringTagsForSparseFieldsAndPreservesIdentityThroughRenames()
    {
        var file = FileOf("Notice");
        var message = file.MessageType[0];
        message.Options = StableId("legacy.notice");
        message.ReservedRange.Add(new DescriptorProto.Types.ReservedRange { Start = 2, End = 100 });
        message.Field.Add(new FieldDescriptorProto { Name = "id", Number = 1, Type = FieldType.String });
        message.Field.Add(new FieldDescriptorProto { Name = "new_value", Number = 536870911, Type = FieldType.Bytes });
        var source = Generate(file);
        Assert.That(source, Does.Contain("Id = \"legacy.notice\"").And.Contain("string Id_"));
        Assert.That(source, Does.Contain("Key(\"536870911\")").And.Contain("NewValue"));
        message.Name = "AnotherNotice";
        message.Field[1].Name = "value";
        var renamed = Generate(file);
        Assert.That(renamed, Does.Contain("legacy.notice").And.Contain("Key(\"536870911\")"));
        Assert.That(renamed, Does.Not.Contain("OpCode").And.Not.Contain("Google.Protobuf"));
        Assert.That(Generate(file), Is.EqualTo(renamed));
    }

    [Test]
    public void GroupsMethodsAndReferencesImportedResponseWithoutEmittingIt()
    {
        var file = FileOf("Find", "Get");
        var dependency = FileOf("Info");
        dependency.Package = "shared";
        dependency.Name = "shared.proto";
        dependency.Options = null;
        var service = new ServiceDescriptorProto { Name = "Quest" };
        file.Service.Add(service);
        foreach (var message in file.MessageType)
            service.Method.Add(new MethodDescriptorProto { Name = message.Name, InputType = ".game.quest." + message.Name, OutputType = ".shared.Info" });
        file.MessageType[0].Field.Add(new FieldDescriptorProto
        {
            Name = "info", Type = FieldType.Message, TypeName = ".shared.Info", Number = 1, Label = Label.Repeated
        });
        var source = Generate(file, dependency);
        Assert.That(source, Does.Contain("QuestClient").And.Contain("IRequest<global::Shared.Info>"));
        Assert.That(source, Does.Contain("Call<global::Game.Quest.Find, global::Shared.Info>").And.Contain("List<global::Shared.Info>"));
        Assert.That(source, Does.Contain("game.quest.Get").And.Not.Contain("class Info"));
        Assert.That(CSharpSyntaxTree.ParseText(source).GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
    }

    [Test]
    public void RejectsDuplicateStableIdentityAcrossBuiltInAndUserFiles()
    {
        var user = FileOf("Notice");
        var builtin = FileOf("StatusRequest");
        builtin.Name = "editor.proto";
        builtin.Package = "obframework.editor";
        user.MessageType[0].Options = StableId("obframework.editor.StatusRequest");
        Assert.That(() => Generate(user, builtin), Throws.InvalidOperationException.With.Message.Contains("duplicate message ID"));
    }

    [Test]
    public void RejectsAmbiguousResponsePairing()
    {
        var file = FileOf("Find", "A", "B");
        foreach (var response in new[] { "A", "B" })
            file.Service.Add(new ServiceDescriptorProto
            {
                Name = "Service" + response,
                Method = { new MethodDescriptorProto { Name = "Find", InputType = ".game.quest.Find", OutputType = ".game.quest." + response } }
            });
        Assert.That(() => Generate(file), Throws.InvalidOperationException.With.Message.Contains("conflicting responses"));
    }

    [Test]
    public void EscapesCSharpKeywordsInNamespaceMessageAndMethodNames()
    {
        var file = FileOf("class", "reply");
        file.Options.CsharpNamespace = "My.namespace";
        file.Service.Add(new ServiceDescriptorProto
        {
            Name = "Api", Method = { new MethodDescriptorProto
            {
                Name = "return", InputType = ".game.quest.class", OutputType = ".game.quest.reply"
            } }
        });
        var source = Generate(file);
        Assert.That(source, Does.Contain("My.@namespace.@class").And.Contain("@return("));
        Assert.That(CSharpSyntaxTree.ParseText(source).GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
    }

    [TestCase("field options")]
    [TestCase("reserved")]
    [TestCase("oneof")]
    [TestCase("optional")]
    [TestCase("streaming")]
    [TestCase("map")]
    [TestCase("enum")]
    public void ReportsFileAndUnsupportedConstruct(string reason)
    {
        var file = FileOf("Example");
        var message = file.MessageType[0];
        var field = new FieldDescriptorProto { Name = "data", Number = 7, Type = FieldType.String };
        message.Field.Add(field);
        switch (reason)
        {
            case "field options": field.Options = new FieldOptions { Deprecated = true }; break;
            case "reserved": message.ReservedName.Add("data"); break;
            case "oneof":
            case "optional":
                field.OneofIndex = 0;
                field.Proto3Optional = reason == "optional";
                message.OneofDecl.Add(new OneofDescriptorProto { Name = "_data" });
                break;
            case "streaming":
                file.Service.Add(new ServiceDescriptorProto { Name = "Chat", Method = { new MethodDescriptorProto { Name = "Post", ClientStreaming = true } } });
                break;
            case "map": message.NestedType.Add(new DescriptorProto { Name = "MapEntry", Options = new MessageOptions { MapEntry = true } }); break;
            case "enum": file.EnumType.Add(new EnumDescriptorProto { Name = "Kind" }); break;
        }
        Assert.That(() => Generate(file), Throws.InvalidOperationException.With.Message.Contains(file.Name).And.Message.Contains(reason));
    }
}
