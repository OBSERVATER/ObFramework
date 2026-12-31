using ObFramework.Cli.Commands.Config;
using ObFramework.Cli.Commands.Plugin;
using ObFramework.Cli.Core;
using ObFramework.Core.Plugins.Ini;

namespace ObFramework.Cli.Commands.Ui;

internal enum UiModuleActivationState
{
    DisabledByDefault = 0,
    DisabledByProject = 1,
    EnabledByProject = 2,
    EnabledBySwitch = 3,
}

internal static class UICliModule
{
    public const string CommandName = "ui";
    public const string PluginId = "obf.ui";
    public const string EnableEnvVar = "OB_ENABLE_UI";

    public static void Register(CliModule cli)
    {
        ArgumentNullException.ThrowIfNull(cli);
        var args = Environment.GetCommandLineArgs();
        var (_, state) = ResolveProject(GetOptionValue(args, "--project"));
        if (state is UiModuleActivationState.EnabledByProject or UiModuleActivationState.EnabledBySwitch)
            cli.InjectCommand<UiCommand>(CommandName);
        else if (args.Length > 1 && args[1].Equals(CommandName, StringComparison.OrdinalIgnoreCase))
            Console.Error.WriteLine(GetDisabledUsageMessage(state));
    }

    public static string GetDisabledUsageMessage(UiModuleActivationState state) => state switch
    {
        UiModuleActivationState.DisabledByProject =>
            $"UI CLI module is disabled because project config disables '{PluginId}' (setup.json modules.plugins.disabledBuiltins or plugins.ini Enabled=false).",
        _ =>
            $"UI CLI module is disabled by default. Enable '{PluginId}' in project plugins.ini ([Plugin:{PluginId}] Enabled=true), or set {EnableEnvVar}=1."
    };

    // Registration and execution must agree, including interactive commands targeting another project.
    internal static (string? Root, UiModuleActivationState State) ResolveProject(string? project)
    {
        try
        {
            project = NonEmpty(project) ?? NonEmpty(Environment.GetEnvironmentVariable(PluginContext.EnvProjectRoot));
            var cwd = Directory.GetCurrentDirectory();
            var root = project == null ? FindProjectRoot(cwd) : SetupJsonDiscovery.ResolvePath(project, cwd);
            if (File.Exists(root) && Path.GetFileName(root).Equals(SetupJsonDocument.DefaultFileName, StringComparison.OrdinalIgnoreCase))
                root = Path.GetDirectoryName(root)!;

            var setupFile = Path.Combine(root, SetupJsonDocument.DefaultFileName);
            SetupJsonDocument? setup = null;
            if (File.Exists(setupFile))
            {
                setup = SetupJsonDocument.Load(setupFile);
                var plugins = setup.GetModuleConfig<PluginsSetupData>(PluginsSetupData.SectionName);
                if (plugins?.DisabledBuiltins?.Contains(PluginId, StringComparer.OrdinalIgnoreCase) == true)
                    return (root, UiModuleActivationState.DisabledByProject);
                if (setup.TryGetAbsoluteRoot(out var configuredRoot, out _))
                    root = configuredRoot;
            }

            if (Directory.Exists(root))
            {
                var iniPath = FindPluginsIni(root, setup);
                if (File.Exists(iniPath))
                {
                    var ini = new PluginIniRuntime(File.ReadAllText(iniPath));
                    var entry = ini.Entries.FirstOrDefault(e => string.Equals(e.Id, PluginId, StringComparison.OrdinalIgnoreCase));
                    if (entry != null)
                        return (root, entry.Enabled ? UiModuleActivationState.EnabledByProject : UiModuleActivationState.DisabledByProject);
                }
            }
            else root = null;
            return (root, IsTruthy(Environment.GetEnvironmentVariable(EnableEnvVar))
                ? UiModuleActivationState.EnabledBySwitch : UiModuleActivationState.DisabledByDefault);
        }
        catch (Exception ex) when (ex is SetupConfigException or FormatException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (null, UiModuleActivationState.DisabledByProject);
        }
    }

    private static string FindProjectRoot(string startDir)
    {
        for (var dir = new DirectoryInfo(startDir); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, SetupJsonDocument.DefaultFileName)) ||
                File.Exists(Path.Combine(dir.FullName, "project.godot")) ||
                File.Exists(Path.Combine(dir.FullName, "ProjectSettings", "ProjectVersion.txt")) ||
                dir.EnumerateFiles("*.uproject", SearchOption.TopDirectoryOnly).Any())
                return dir.FullName;
        }
        return startDir;
    }

    private static string? FindPluginsIni(string projectRoot, SetupJsonDocument? setup)
    {
        if (File.Exists(Path.Combine(projectRoot, "project.godot")))
            return Path.Combine(projectRoot, "ObFramework", "plugins.ini");
        if (File.Exists(Path.Combine(projectRoot, "ProjectSettings", "ProjectVersion.txt")))
            return Path.Combine(projectRoot, "Assets", "Resources", "ObFramework", "plugins.ini.txt");
        if (Directory.EnumerateFiles(projectRoot, "*.uproject", SearchOption.TopDirectoryOnly).Any())
            return Path.Combine(projectRoot, "Config", "ObFramework", "plugins.ini");

        if (setup != null)
        {
            if (setup.HasModuleSection("godot"))
                return Path.Combine(projectRoot, "ObFramework", "plugins.ini");
            if (setup.HasModuleSection("unity"))
                return Path.Combine(projectRoot, "Assets", "Resources", "ObFramework", "plugins.ini.txt");
            if (setup.HasModuleSection("unreal"))
                return Path.Combine(projectRoot, "Config", "ObFramework", "plugins.ini");
        }
        return null;
    }

    private static string? GetOptionValue(IReadOnlyList<string> args, params string[] optionNames)
    {
        for (int i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg == "--")
                break;

            foreach (var option in optionNames)
            {
                if (string.Equals(arg, option, StringComparison.OrdinalIgnoreCase))
                    return i + 1 < args.Count && args[i + 1] != "--" ? args[i + 1] : null;
                var prefix = option + "=";
                if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return arg.Substring(prefix.Length);
            }
        }
        return null;
    }

    private static string? NonEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static bool IsTruthy(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var v = value.Trim();
        return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }
}
