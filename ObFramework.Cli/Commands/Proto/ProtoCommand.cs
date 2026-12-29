using System.ComponentModel;
using Google.Protobuf.Reflection;
using Spectre.Console.Cli;

namespace ObFramework.Cli.Commands.Proto;

public sealed class ProtoCommandSettings : CommandSettings
{
    [CommandArgument(0, "<action>")]
    public string Action { get; init; } = "";

    [CommandOption("--input <DIR>")]
    [Description("Directory of user .proto files, including subdirectories")]
    public string? Input { get; init; }

    [CommandOption("--output <DIR>")]
    [Description("Dedicated generated C# directory")]
    public string? Output { get; init; }

    [CommandOption("--import <DIR>")]
    [Description("Additional protocol import root (repeatable, dependencies only)")]
    public string[] Imports { get; init; } = [];

    [CommandOption("--builtin")]
    [Description("Export the bundled editor protocol separately")]
    public bool Builtin { get; init; }

    [CommandOption("--protoc <PATH>")]
    [Description("Path to official protoc (otherwise OB_PROTOC, PATH or local Grpc.Tools)")]
    public string? Protoc { get; init; }
}

public sealed class ProtoCommand : AsyncCommand<ProtoCommandSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ProtoCommandSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            await Generate(settings, cancellationToken);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"proto generate: {error.Message}");
            return 1;
        }
    }

    internal static async Task Generate(ProtoCommandSettings settings, CancellationToken ct)
    {
        if (settings.Action != "generate" || string.IsNullOrWhiteSpace(settings.Output) ||
            settings.Builtin == !string.IsNullOrWhiteSpace(settings.Input) || settings.Builtin && settings.Imports.Length != 0)
            throw new ArgumentException("Use ob proto generate (--input <dir> [--import <dir>] | --builtin) --output <dir> [--protoc <path>].");

        var output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.Output));
        var input = settings.Builtin ? null : RequireDirectory(settings.Input!);
        var imports = settings.Imports.Select(RequireDirectory).ToList();
        var roots = new List<string>();
        if (input != null)
        {
            imports.Insert(0, input);
            foreach (var folder in imports)
            {
                if (IsInside(folder, output) || IsInside(output, folder))
                    throw new ArgumentException("Generated output and protocol roots must be separate directories.");
                if (File.Exists(Path.Combine(folder, "editor.proto")) ||
                    File.Exists(Path.Combine(folder, "obframework/options.proto")))
                    throw new ArgumentException($"Reserved protocol path in '{folder}': editor.proto or obframework/options.proto.");
            }
            roots.AddRange(Directory.EnumerateFiles(input, "*.proto", new EnumerationOptions
                {
                    RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint
                })
                .Select(file => Path.GetRelativePath(input, file).Replace('\\', '/'))
                .Order(StringComparer.Ordinal));
            if (roots.Count == 0) throw new ArgumentException($"No .proto files in '{input}'.");
        }

        var installed = Protoc.Find(settings.Protoc);
        var scratch = Directory.CreateTempSubdirectory("ob-proto-").FullName;
        try
        {
            var compiler = Protoc.Prepare(installed, scratch);
            var version = await Protoc.VersionString(compiler, ct);
            Extract(scratch, "editor.proto");
            Extract(scratch, "obframework/options.proto");
            var descriptor = Path.Combine(scratch, "contracts.pb");
            var args = new List<string> { "--include_imports", "--include_source_info", "--descriptor_set_out=" + descriptor };
            foreach (var folder in imports.Prepend(scratch).Concat(Protoc.Includes(installed)))
                args.Add("--proto_path=" + folder);
            // Include editor identities in collision checks even without a user import.
            args.Add(Path.Combine(scratch, "editor.proto"));
            if (settings.Builtin) roots.Add("editor.proto");
            else args.AddRange(roots.Select(file => Path.Combine(input!, file)));
            await Protoc.Run(compiler, args, ct);
            using var stream = File.OpenRead(descriptor);
            var descriptors = FileDescriptorSet.Parser.ParseFrom(stream);
            var files = ProtoEmitter.Generate(descriptors, roots);
            var changed = ProtoOutput.Publish(output, files, settings.Builtin, ct);
            Console.WriteLine($"{version}: {(changed ? "generated" : "unchanged")} {files.Count} file(s) in {output}");
        }
        finally { Directory.Delete(scratch, recursive: true); }
    }

    private static string RequireDirectory(string path) =>
        Directory.Exists(path) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) :
            throw new DirectoryNotFoundException($"Protocol directory does not exist: '{path}'.");

    private static bool IsInside(string path, string parent)
    {
        var relative = Path.GetRelativePath(parent, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
               !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static void Extract(string scratch, string file)
    {
        var resource = "ObFramework.Cli.Protocol." + Path.GetFileName(file);
        using var source = typeof(ProtoCommand).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing bundled protocol '{file}'.");
        var target = Path.Combine(scratch, file);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var destination = File.Create(target);
        source.CopyTo(destination);
    }
}
