using ObFramework.Cli.Commands.Config;
using ObFramework.Core;
using ObFramework.Utility.Enums;

namespace ObFramework.Cli.Commands.Plugin;

public sealed class PluginsSetupData
{
    public const string SectionName = "plugins";
    public List<string> DisabledBuiltins { get; set; } = new();
}

public sealed class PluginContext
{
    public const string EnvProjectRoot = "OB_PROJECT_ROOT";

    public string ProjectRoot { get; }
    public SetupJsonDocument SetupDocument { get; }
    public EEngineKind Engine { get; }
    public string ActivePluginsDir { get; }
    public string DisabledPluginsDir { get; }
    public string PluginsIniPath { get; }
    public string GeneratedRegistryPath { get; }
    public string MsBuildPropsPath => Path.Combine(ProjectRoot, ".obf", "ObFramework.Plugins.g.props");
    private PluginContext(
        string projectRoot,
        SetupJsonDocument setupDocument,
        EEngineKind engine,
        string activePluginsDir,
        string disabledPluginsDir,
        string pluginsIniPath,
        string generatedRegistryPath)
    {
        ProjectRoot = projectRoot;
        SetupDocument = setupDocument;
        Engine = engine;
        ActivePluginsDir = activePluginsDir;
        DisabledPluginsDir = disabledPluginsDir;
        PluginsIniPath = pluginsIniPath;
        GeneratedRegistryPath = generatedRegistryPath;
    }

    public HashSet<string> GetDisabledBuiltins()
    {
        var data = SetupDocument.GetModuleConfig<PluginsSetupData>(PluginsSetupData.SectionName);
        return data == null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(data.DisabledBuiltins, StringComparer.OrdinalIgnoreCase);
    }

    public void SetBuiltinEnabled(string pluginId, bool enabled)
    {
        var set = GetDisabledBuiltins();
        if (enabled)
            set.Remove(pluginId);
        else
            set.Add(pluginId);

        var data = new PluginsSetupData
        {
            DisabledBuiltins = set.OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList()
        };

        SetupDocument.SetModuleConfig(PluginsSetupData.SectionName, data);
        SetupDocument.Save();
    }

    public static PluginContext Resolve(string? explicitProject = null, string? startDirectory = null)
    {
        string? setupFile = ResolveSetupFile(explicitProject, startDirectory);
        if (setupFile == null)
            throw new SetupConfigException(
                $"Could not find '{SetupJsonDocument.DefaultFileName}'. Run inside a project, pass --project, or set {EnvProjectRoot}.");

        var doc = SetupJsonDocument.Load(setupFile);
        string root = doc.GetAbsoluteRoot();
        EEngineKind engine = DetectEngine(root, doc);
        string disabledDir = Path.Combine(root, ".obf", "disabled-plugins");

        return engine switch
        {
            EEngineKind.Unity => new PluginContext(
                root, doc, engine,
                Path.Combine(root, "Assets", "ObFramework", "Plugins"),
                disabledDir,
                Path.Combine(root, "Assets", "Resources", "ObFramework", "plugins.ini.txt"),
                Path.Combine(root, "Assets", "ObFramework", "Generated", "GeneratedPluginRegistry.g.cs")),

            EEngineKind.Godot => new PluginContext(
                root, doc, engine,
                Path.Combine(root, "ObFramework", "Plugins"),
                disabledDir,
                Path.Combine(root, "ObFramework", "plugins.ini"),
                Path.Combine(root, "ObFramework", "Generated", "GeneratedPluginRegistry.g.cs")),

            EEngineKind.UnrealSharp => new PluginContext(
                root, doc, engine,
                Path.Combine(root, "Script", "ObFramework", "Plugins"),
                disabledDir,
                Path.Combine(root, "Config", "ObFramework", "plugins.ini"),
                Path.Combine(root, "Script", "ObFramework", "Generated", "GeneratedPluginRegistry.g.cs")),

            _ => throw new SetupConfigException($"Unsupported engine: {engine}")
        };
    }

    private static string? ResolveSetupFile(string? explicitProject, string? startDirectory)
    {
        string? target = !string.IsNullOrWhiteSpace(explicitProject)
            ? explicitProject
            : Environment.GetEnvironmentVariable(EnvProjectRoot);

        if (string.IsNullOrWhiteSpace(target))
            return SetupJsonDiscovery.FindSetupFile(startDirectory);

        string fullPath = SetupJsonDiscovery.ResolvePath(target, startDirectory);
        if (Directory.Exists(fullPath))
        {
            string candidate = Path.Combine(fullPath, SetupJsonDocument.DefaultFileName);
            if (!File.Exists(candidate))
                throw new SetupConfigException($"'{SetupJsonDocument.DefaultFileName}' not found in '{fullPath}'.");
            return candidate;
        }

        return SetupJsonDiscovery.ResolveSetupFile(fullPath, startDirectory, requireExplicitFileExists: true);
    }

    private static EEngineKind DetectEngine(string root, SetupJsonDocument doc)
    {
        if (File.Exists(Path.Combine(root, "ProjectSettings", "ProjectVersion.txt")))
            return EEngineKind.Unity;
        if (File.Exists(Path.Combine(root, "project.godot")))
            return EEngineKind.Godot;
        if (Directory.Exists(root) && Directory.EnumerateFiles(root, "*.uproject", SearchOption.TopDirectoryOnly).Any())
            return EEngineKind.UnrealSharp;

        if (doc.HasModuleSection("unity")) return EEngineKind.Unity;
        if (doc.HasModuleSection("godot")) return EEngineKind.Godot;
        if (doc.HasModuleSection("unreal")) return EEngineKind.UnrealSharp;

        throw new SetupConfigException($"Cannot detect target engine at '{root}'.");
    }
}