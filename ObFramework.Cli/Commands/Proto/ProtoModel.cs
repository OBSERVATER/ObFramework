using Google.Protobuf;
using Google.Protobuf.Reflection;
using FieldType = Google.Protobuf.Reflection.FieldDescriptorProto.Types.Type;
using Label = Google.Protobuf.Reflection.FieldDescriptorProto.Types.Label;

namespace ObFramework.Cli.Commands.Proto;

internal sealed record ProtoField(string Name, int Number, string Type, string Initializer);
internal sealed record ProtoMessage(string Name, string Id, string? Response, IReadOnlyList<ProtoField> Fields);
internal sealed record ProtoMethod(string Name, string Request, string Response);
internal sealed record ProtoService(string Name, IReadOnlyList<ProtoMethod> Methods);
internal sealed record ProtoModel(string Namespace, IReadOnlyList<ProtoMessage> Messages, IReadOnlyList<ProtoService> Services)
{
    private sealed record Declaration(string File, string Type, string Id);
    private const int StableIdField = 50001;
    private static readonly HashSet<string> Keywords = (
        "abstract as base bool break byte case catch char checked class const continue decimal default delegate do double " +
        "else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal " +
        "is lock long namespace new null object operator out override params private protected public readonly ref return " +
        "sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked " +
        "unsafe ushort using virtual void volatile while __arglist __makeref __reftype __refvalue")
        .Split(' ').ToHashSet(StringComparer.Ordinal);

    private static string Escape(string identifier) => Keywords.Contains(identifier) ? "@" + identifier : identifier;

    public static IReadOnlyDictionary<string, ProtoModel> Build(FileDescriptorSet descriptors, IReadOnlyCollection<string> inputs)
    {
        var roots = inputs.ToHashSet(StringComparer.Ordinal);
        var files = descriptors.File.Where(f => f.Name is not ("google/protobuf/descriptor.proto" or "obframework/options.proto"))
            .OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
        var declarations = new Dictionary<string, Declaration>(StringComparer.Ordinal);
        var identities = new Dictionary<string, string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var result = new Dictionary<string, ProtoModel>(StringComparer.OrdinalIgnoreCase);

        // Index every imported symbol before resolving fields and services, including built-in
        // protocols whose physical C# types are supplied by the runtime package.
        foreach (var file in files)
        {
            if (file.Syntax != "proto3") throw Error(file, "only proto3 syntax is supported");
            if (file.Extension.Count != 0) throw Error(file, $"unsupported extension '{file.Extension[0].Name}'");
            if (file.EnumType.Count != 0) throw Error(file, $"unsupported enum '{file.EnumType[0].Name}'");
            var ns = NamespaceOf(file);
            foreach (var message in file.MessageType)
            {
                string full = FullName(file, message.Name);
                string type = Qualify(ns, Escape(message.Name));
                string id = Identity(file, message, full);
                if (!identities.TryAdd(id, full))
                    throw Error(file, $"duplicate message ID '{id}' for '{full}' and '{identities[id]}'");
                if (!names.Add(type) || !declarations.TryAdd("." + full, new(file.Name, type, id)))
                    throw Error(file, $"duplicate message or C# type '{type}'");
            }
        }

        var importedRequests = files.Where(f => !roots.Contains(f.Name)).SelectMany(f => f.Service)
            .SelectMany(s => s.Method).Select(m => m.InputType).ToHashSet(StringComparer.Ordinal);
        var responses = new Dictionary<string, string>(StringComparer.Ordinal);
        var services = new Dictionary<string, List<ProtoService>>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var clients = new List<ProtoService>();
            services.Add(file.Name, clients);
            foreach (var service in file.Service)
            {
                string client = service.Name + "Client";
                if (!names.Add(Qualify(NamespaceOf(file), client))) throw Error(file, $"duplicate client '{client}'");
                var methods = new List<ProtoMethod>();
                var members = new HashSet<string>(StringComparer.Ordinal) { client, "_connection" };
                foreach (var rpc in service.Method)
                {
                    string location = $"{service.Name}.{rpc.Name}";
                    if (rpc.ClientStreaming || rpc.ServerStreaming) throw Error(file, $"{location}: streaming RPC is unsupported");
                    if (!members.Add(rpc.Name)) throw Error(file, $"{location}: duplicate or conflicting client member");
                    var request = Resolve(file, location, rpc.InputType);
                    var response = Resolve(file, location, rpc.OutputType);
                    if (roots.Contains(file.Name) && !roots.Contains(request.File) &&
                        !importedRequests.Contains(rpc.InputType))
                        throw Error(file, $"{location}: request '{rpc.InputType}' must be generated with this service");
                    if (responses.TryGetValue(rpc.InputType, out var previous) && previous != response.Type)
                        throw Error(file, $"{location}: request '{rpc.InputType}' has conflicting responses '{previous}' and '{response.Type}'");
                    responses[rpc.InputType] = response.Type;
                    methods.Add(new(Escape(rpc.Name), request.Type, response.Type));
                }
                clients.Add(new(client, methods));
            }
        }

        foreach (var file in files.Where(f => roots.Contains(f.Name)))
        {
            var messages = new List<ProtoMessage>();
            foreach (var message in file.MessageType)
            {
                string name = "." + FullName(file, message.Name);
                if (message.OneofDecl.Count != 0)
                {
                    var field = message.Field.First(f => f.HasOneofIndex);
                    throw Error(file, $"{name}.{field.Name}: {(field.Proto3Optional ? "optional presence" : "oneof")} is unsupported");
                }
                if (message.NestedType.Count != 0)
                {
                    var nested = message.NestedType[0];
                    throw Error(file, $"{name}.{nested.Name}: {(nested.Options?.MapEntry == true ? "map" : "nested message")} is unsupported");
                }
                if (message.EnumType.Count != 0) throw Error(file, $"{name}.{message.EnumType[0].Name}: nested enum is unsupported");
                var fields = new List<ProtoField>();
                var members = new HashSet<string>(StringComparer.Ordinal) { "Id", "MessageId", message.Name };
                if (members.Count != 3) throw Error(file, $"{name}: conflicts with the message identity contract");
                var numbers = new HashSet<int>();
                foreach (var field in message.Field.OrderBy(f => f.Number))
                {
                    var location = $"{name}.{field.Name}";
                    if (field.Proto3Optional || field.HasOneofIndex || field.Label == Label.Required)
                        throw Error(file, $"{location}: optional, required and oneof presence are unsupported");
                    if (field.Options?.CalculateSize() > 0 || field.HasDefaultValue)
                        throw Error(file, $"{location}: unsupported field options or default value");
                    if (field.Number is <= 0 or > 536870911 or (>= 19000 and <= 19999) || !numbers.Add(field.Number)
                        || message.ReservedRange.Any(r => field.Number >= r.Start && field.Number < r.End)
                        || message.ReservedName.Contains(field.Name))
                        throw Error(file, $"{location}: invalid, duplicate or reserved field '{field.Name}' ({field.Number})");
                    var property = Pascal(field.Name);
                    if (property is "Id" or "MessageId" || property == message.Name) property += "_";
                    if (!members.Add(property)) throw Error(file, $"{location}: duplicate C# property '{property}'");
                    var type = field.Type switch
                    {
                        FieldType.Int32 or FieldType.Sint32 or FieldType.Sfixed32 => "int",
                        FieldType.Int64 or FieldType.Sint64 or FieldType.Sfixed64 => "long",
                        FieldType.Uint32 or FieldType.Fixed32 => "uint",
                        FieldType.Uint64 or FieldType.Fixed64 => "ulong",
                        FieldType.Bool => "bool",
                        FieldType.String => "string",
                        FieldType.Bytes => "byte[]",
                        FieldType.Float => "float",
                        FieldType.Double => "double",
                        FieldType.Message => Resolve(file, location, field.TypeName).Type,
                        _ => throw Error(file, $"{location}: unsupported type '{field.Type}'")
                    };
                    string initial = type switch
                    {
                        "string" => " = string.Empty;",
                        "byte[]" => " = global::System.Array.Empty<byte>();",
                        _ => ""
                    };
                    if (field.Label == Label.Repeated)
                    {
                        type = $"global::System.Collections.Generic.List<{type}>";
                        initial = $" = new {type}();";
                    }
                    else if (field.Type == FieldType.Message) type += "?";
                    fields.Add(new(property, field.Number, type, initial));
                }
                messages.Add(new(Escape(message.Name), declarations[name].Id, responses.GetValueOrDefault(name), fields));
            }
            if (!file.Name.EndsWith(".proto", StringComparison.Ordinal) ||
                file.Name.Split('/').Any(p => p is "" or "." or ".." || p.IndexOfAny(['\\', ':']) >= 0))
                throw Error(file, "invalid input path");
            if (!result.TryAdd(file.Name[..^6] + ".g.cs", new(NamespaceOf(file), messages, services[file.Name])))
                throw Error(file, "duplicate output path");
        }
        foreach (string input in roots)
            if (!files.Any(f => f.Name == input)) throw new InvalidOperationException($"Missing descriptor for '{input}'.");
        return result;

        Declaration Resolve(FileDescriptorProto file, string location, string type) =>
            declarations.TryGetValue(type, out var declaration) ? declaration :
                throw Error(file, $"{location}: unsupported or missing message '{type}'");
    }

    private static string Identity(FileDescriptorProto file, DescriptorProto message, string fallback)
    {
        if (message.Options == null) return fallback;
        // protoc preserves custom options as extension fields in the descriptor. Read the
        // official option directly so the tool needs no compiled copy of options.proto.
        using var reader = new CodedInputStream(message.Options.ToByteArray());
        string? id = null;
        uint tag;
        while ((tag = reader.ReadTag()) != 0)
        {
            if (id != null) throw Error(file, $"{fallback}: multiple message options are unsupported");
            if (tag != (StableIdField << 3 | 2)) throw Error(file, $"{fallback}: unsupported message option {tag >> 3}");
            id = reader.ReadString();
            if (string.IsNullOrWhiteSpace(id) || id != id.Trim() || id.Any(char.IsControl))
                throw Error(file, $"{fallback}: invalid stable_id");
        }
        return id ?? fallback;
    }

    private static string FullName(FileDescriptorProto file, string name) =>
        file.Package.Length == 0 ? name : file.Package + "." + name;

    private static string NamespaceOf(FileDescriptorProto file)
    {
        if (file.Options?.HasCsharpNamespace != true)
            return file.Package.Length == 0 ? "" : string.Join(".", file.Package.Split('.').Select(Pascal));
        string value = file.Options.CsharpNamespace;
        if (value.Split('.').Any(s => s.Length == 0 || char.IsDigit(s[0]) || s.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_')))
            throw Error(file, $"invalid csharp_namespace '{value}'");
        return string.Join(".", value.Split('.').Select(Escape));
    }

    private static string Qualify(string ns, string name) => "global::" + (ns == "" ? "" : ns + ".") + name;

    private static string Pascal(string name)
    {
        string value = string.Concat(name.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => char.ToUpperInvariant(s[0]) + s[1..]));
        return value.Length == 0 || char.IsDigit(value[0]) ? "_" + value : value;
    }

    private static InvalidOperationException Error(FileDescriptorProto file, string message) =>
        new($"{file.Name}: {message}.");
}
