using System.Text.Json;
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
    public string DefaultManagedProject => Path.Combine(_scriptDirectory, "Managed" + _name, "Managed" + _name + ".csproj");

    public string FindOrCreateManagedProject(InitContext context)
    {
        if (!File.Exists(Path.Combine(_pluginDirectory, "UnrealSharp.Shared.props")) ||
            !File.Exists(Path.Combine(_pluginDirectory, "Binaries", "Managed", "net10.0", "UnrealSharp.dll")))
            throw new InvalidOperationException($"Build UnrealSharp in '{_pluginDirectory}' before running ob init.");
        _automationTool = FindAutomationTool(context.UnrealEngineRoot);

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
        ToolProcess.Run("dotnet", [automation, command, $"-ScriptDir={_root}", $"-ScriptsForProject={_project}",
                $"-Project={_project}", .. options], Path.GetDirectoryName(automation)!, context.CancellationToken);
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
