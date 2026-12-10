using System.IO;
using ObFramework.Core;
using ObFramework.Core.Plugins.Ini;

namespace ObFramework.Adapter.UnrealSharp.Core;

public static class UnrealPluginIniLoader
{
    public const string DefaultRelativePath = "ObFramework/plugins.ini";

    public static PluginIniRuntime Load(string projectConfigDir, string relativePath = DefaultRelativePath)
    {
        string fullPath = Path.Combine(projectConfigDir, relativePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"Plugin config file not found at '{fullPath}'. Run 'ob plugin' to generate it.", fullPath);

        return new PluginIniRuntime(File.ReadAllText(fullPath));
    }
}