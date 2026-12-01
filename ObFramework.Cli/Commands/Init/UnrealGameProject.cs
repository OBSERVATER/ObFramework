using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Microsoft.Win32;
using ObFramework.Cli.Unity;

namespace ObFramework.Cli.Commands.Init;

internal sealed class UnrealGameProject
{
    private readonly string _root;
    private readonly string _project;
    private readonly string _name;
    private readonly string _scriptDirectory;
    private readonly string _pluginDirectory;
    private string? _automationTool;

    public UnrealGameProject(InitContext context)
    {
        _root = context.Root;
        var projects = Directory.GetFiles(_root, "*.uproject");
        if (projects.Length != 1)
            throw new ArgumentException($"Expected one .uproject in '{_root}'.");
        _project = projects[0];
        _name = Path.GetFileNameWithoutExtension(_project);

        _pluginDirectory = Path.Combine(_root, "Plugins", "UnrealSharp");
        var scriptDirectory = "Script";
        var config = Path.Combine(_pluginDirectory, "Config", "UnrealSharp.Settings.json");
        if (File.Exists(config))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(config));
            if (json.RootElement.TryGetProperty("ScriptDirectoryName", out var property))
                scriptDirectory = property.GetString() ?? scriptDirectory;
        }
        _scriptDirectory = PathInDirectory(scriptDirectory, _root);
    }

    public string ManagedOutput => Path.Combine(_root, "Binaries", "Managed", "net10.0");
    public string AdapterDirectory
    {
        get
        {
            var candidate = Path.Combine(_root, "ObFramework");
            var relative = Path.GetRelativePath(candidate, _scriptDirectory);
            return Path.IsPathRooted(relative) || relative == ".." ||
                relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                ? candidate
                : Path.Combine(_root, "ObFramework.UnrealSharp");
        }
    }

    public string DefaultManagedProject => Path.Combine(_scriptDirectory, "Managed" + _name, "Managed" + _name + ".csproj");

    public string FindOrCreateManagedProject(InitContext context)
    {
        _automationTool = FindAutomationTool(context.UnrealEngineRoot);
        EnsurePlugin(context);

        var existing = FindManagedProject(context);
        if (existing != null) return existing;

        var defaultProject = DefaultManagedProject;
        var name = Path.GetFileNameWithoutExtension(defaultProject);
        Console.WriteLine($"Init: generating UnrealSharp project '{name}'.");
        RunAutomation(context, "GenerateProject", $"-ProjectName={name}",
            $"-ProjectFolder={Path.GetDirectoryName(defaultProject)}", "-GenerateSolution");
        if (!IsGameProject(defaultProject))
            throw new InvalidOperationException($"UnrealSharp did not generate '{defaultProject}'.");
        return defaultProject;
    }

    public string? FindManagedProject(InitContext context)
    {
        if (context.UnrealCsproj != null)
        {
            var path = PathInDirectory(Path.GetFullPath(context.UnrealCsproj, _root), _scriptDirectory);
            if (IsGameProject(path)) return path;
            throw new ArgumentException($"'{path}' is not an UnrealSharp game .csproj.");
        }

        var defaultProject = DefaultManagedProject;
        if (IsGameProject(defaultProject)) return defaultProject;

        var existingProject = Path.Combine(_scriptDirectory, _name, _name + ".csproj");
        if (IsGameProject(existingProject)) return existingProject;

        if (Directory.Exists(_scriptDirectory))
        {
            var candidates = Directory.EnumerateFiles(_scriptDirectory, "*.csproj", new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    AttributesToSkip = FileAttributes.ReparsePoint
                })
                .Where(IsGameProject).Take(2).ToArray();
            if (candidates.Length == 1) return candidates[0];
            if (candidates.Length > 1)
                throw new ArgumentException("Multiple UnrealSharp C# projects found. Specify the game project with --unreal-csproj.");
        }

        return null;
    }

    public void BuildManagedProjects(InitContext context) =>
        RunAutomation(context, "BuildUserSolution", $"-OutputPath={ManagedOutput}", "-TargetConfiguration=Development");

    private void RunAutomation(InitContext context, string command, params string[] options)
    {
        var automation = _automationTool ??= FindAutomationTool(context.UnrealEngineRoot);
        ToolProcess.RunWithEnvironment("dotnet", [automation, command, $"-ScriptDir={_root}", $"-ScriptsForProject={_project}",
                $"-Project={_project}", .. options], Path.GetDirectoryName(automation)!, context.CancellationToken,
            AutomationEnvironment());
    }

    private bool IsGameProject(string path)
    {
        if (!File.Exists(path) || !string.Equals(Path.GetExtension(path), ".csproj", StringComparison.OrdinalIgnoreCase))
            return false;

        var name = Path.GetFileNameWithoutExtension(path);
        if (name.EndsWith(".Glue", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".RuntimeGlue", StringComparison.OrdinalIgnoreCase))
            return false;

        var parts = Path.GetRelativePath(_scriptDirectory, path).Split(Path.DirectorySeparatorChar);
        if (parts.Any(part => part is "obj" or "bin")) return false;

        var project = XDocument.Load(path).Root;
        return project != null && !project.Descendants().Any(property => property.Name.LocalName == "IsEditorOnly" &&
            string.Equals(property.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase));
    }


    private const string PluginOrigin = "https://github.com/UnrealSharp/UnrealSharp.git";
    private static readonly string[] ManagedPrerequisites =
    [
        "net10.0/UnrealSharp.dll", "net10.0/UnrealSharp.Binds.dll", "net10.0/UnrealSharp.Core.dll",
        "net10.0/UnrealSharp.Log.dll", "net10.0/UnrealSharp.Plugins.dll", "net10.0/UnrealSharp.StaticVars.dll",
        "netstandard2.0/Newtonsoft.Json.dll", "netstandard2.0/UnrealSharp.GlueGenerator.dll",
        "netstandard2.0/UnrealSharp.SourceGenerators.dll"
    ];

    private void EnsurePlugin(InitContext context)
    {
        var descriptor = Path.Combine(_pluginDirectory, "UnrealSharp.uplugin");
        if (!File.Exists(descriptor))
        {
            if (File.Exists(_pluginDirectory) ||
                (Directory.Exists(_pluginDirectory) && Directory.EnumerateFileSystemEntries(_pluginDirectory).Any()))
                throw new InvalidOperationException($"'{_pluginDirectory}' exists without UnrealSharp.uplugin. Complete the UnrealSharp checkout there.");

            Console.WriteLine("Init: installing UnrealSharp.");
            var parent = Path.GetDirectoryName(_pluginDirectory)!;
            Directory.CreateDirectory(parent);
            var temporary = Path.Combine(_root, ".obf-unrealsharp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            try
            {
                ToolProcess.Run("git", ["clone", "--depth=1", "--", PluginOrigin, temporary], _root, context.CancellationToken);
                if (!File.Exists(Path.Combine(temporary, "UnrealSharp.uplugin")))
                    throw new InvalidOperationException("The UnrealSharp checkout did not contain UnrealSharp.uplugin.");
                if (Directory.Exists(_pluginDirectory)) Directory.Delete(_pluginDirectory);
                Directory.Move(temporary, _pluginDirectory);
            }
            finally
            {
                if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
            }
        }

        if (!File.Exists(Path.Combine(_pluginDirectory, "UnrealSharp.Shared.props")))
            throw new InvalidOperationException($"The UnrealSharp checkout at '{_pluginDirectory}' is missing UnrealSharp.Shared.props.");

        var platform = OperatingSystem.IsWindows() ? "Win64" :
            OperatingSystem.IsMacOS() ? "Mac" :
            throw new InvalidOperationException("UnrealSharp initialization supports Windows and macOS.");
        var nativeManifest = Path.Combine(_pluginDirectory, "Binaries", platform, "UnrealEditor.modules");
        var ready = File.Exists(nativeManifest) && HasManagedPrerequisites();
        EnablePlugin(addIfMissing: !ready);
        if (ready) return;

        Console.WriteLine("Init: building UnrealSharp and generating UE bindings.");
        var ubt = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(_automationTool)!, "..", "UnrealBuildTool", "UnrealBuildTool.dll"));
        var sourceDirectory = Path.Combine(_root, "Source");
        var conventionalTarget = Path.Combine(sourceDirectory, _name + "Editor.Target.cs");
        var target = File.Exists(conventionalTarget) ? conventionalTarget : Directory.Exists(sourceDirectory)
            ? Directory.EnumerateFiles(sourceDirectory, "*Editor.Target.cs").Order(StringComparer.Ordinal).FirstOrDefault()
            : null;
        var editor = target == null ? "UnrealEditor" : Path.GetFileName(target)[..^".Target.cs".Length];
        ToolProcess.RunWithEnvironment("dotnet",
            [ubt, editor, platform, "Development", $"-Project={_project}", "-WaitMutex"],
            _root, context.CancellationToken, AutomationEnvironment(), TimeSpan.FromMinutes(45));

        // An incremental native build can reuse existing generated bindings without rebuilding the managed DLLs.
        if (!HasManagedPrerequisites())
            RunAutomation(context, "BuildSolution", $"-Folders={Path.Combine(_pluginDirectory, "Managed", "UnrealSharp")}",
                "-TargetConfiguration=Development");
        if (!File.Exists(nativeManifest) || !HasManagedPrerequisites())
            throw new InvalidOperationException($"UnrealSharp build did not produce its native modules and managed bindings in '{_pluginDirectory}'.");
    }

    private IReadOnlyDictionary<string, string>? AutomationEnvironment()
    {
        var directory = Path.GetDirectoryName(_automationTool)!;
        // Installed UE 5.8 may lack the generated UE5Rules project used by UnrealSharp to choose its AutomationTool framework.
        return File.Exists(Path.Combine(directory, "AutomationUtils", "net10.0", "AutomationUtils.Automation.dll"))
            ? new Dictionary<string, string> { ["UE5Rules_DefineConstants"] = "UE_5_8_OR_LATER" }
            : null;
    }

    private bool HasManagedPrerequisites() => ManagedPrerequisites.All(file =>
        File.Exists(Path.Combine(_pluginDirectory, "Binaries", "Managed", file)));

    private void EnablePlugin(bool addIfMissing)
    {
        var document = JsonNode.Parse(File.ReadAllText(_project))?.AsObject()
            ?? throw new InvalidOperationException($"Unable to read Unreal project '{_project}'.");
        var plugins = document["Plugins"]?.AsArray();
        var entry = plugins?.OfType<JsonObject>().FirstOrDefault(plugin =>
            string.Equals((string?)plugin["Name"], "UnrealSharp", StringComparison.OrdinalIgnoreCase));

        if (entry != null)
        {
            if ((bool?)entry["Enabled"] == true) return;
            entry["Enabled"] = true;
        }
        else
        {
            if (!addIfMissing) return;
            if (plugins == null)
            {
                plugins = new JsonArray();
                document["Plugins"] = plugins;
            }
            plugins.Add(new JsonObject { ["Name"] = "UnrealSharp", ["Enabled"] = true });
        }

        ManagedTestScaffold.WriteText(_project, document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), overwrite: true);
    }

    private string FindAutomationTool(string? specifiedRoot)
    {
        var configured = specifiedRoot ?? Environment.GetEnvironmentVariable("UNREAL_ENGINE_ROOT");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var path = AutomationToolPath(Path.GetFullPath(configured));
            return File.Exists(path) ? path : throw new ArgumentException($"Unreal AutomationTool not found at '{path}'.");
        }

        using var json = JsonDocument.Parse(File.ReadAllText(_project));
        var association = json.RootElement.TryGetProperty("EngineAssociation", out var value) ? value.GetString() : null;
        if (OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(association))
        {
            using var installed = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\EpicGames\Unreal Engine\{association}");
            using var source = Registry.CurrentUser.OpenSubKey(@"Software\Epic Games\Unreal Engine\Builds");
            foreach (var root in new[] { installed?.GetValue("InstalledDirectory") as string,
                source?.GetValue(association) as string,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Epic Games", $"UE_{association}"),
                Path.Combine(Path.GetPathRoot(_root)!, "Program Files", "Epic Games", $"UE_{association}") })
            {
                if (root != null && File.Exists(AutomationToolPath(root)))
                    return AutomationToolPath(root);
            }
        }

        throw new InvalidOperationException("Unreal AutomationTool could not be located. Specify --unreal-engine <DIR>.");
    }

    private static string AutomationToolPath(string root) =>
        Path.Combine(root, "Engine", "Binaries", "DotNET", "AutomationTool", "AutomationTool.dll");

    private static string PathInDirectory(string path, string directory)
    {
        var fullPath = Path.GetFullPath(path, directory);
        var relative = Path.GetRelativePath(directory, fullPath);
        if (Path.IsPathRooted(relative) || relative is "." or ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException($"'{path}' must be inside '{directory}'.");
        return fullPath;
    }
}
