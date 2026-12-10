using System.IO;
using ObFramework.Core.Plugins.Ini;
using GodotFileAccess = Godot.FileAccess;

namespace ObFramework.Adapter.Godot.Core
{
    public static class GodotPluginIniLoader
    {
        public const string DefaultResPath = "res://ObFramework/plugins.ini";

        public static PluginIniRuntime Load(string resPath = DefaultResPath)
        {
            if (!GodotFileAccess.FileExists(resPath))
                throw new FileNotFoundException($"Plugin config file not found at '{resPath}'. Run 'ob plugin' to generate it.", resPath);

            using var file = GodotFileAccess.Open(resPath, GodotFileAccess.ModeFlags.Read) ?? throw new IOException($"Failed to open '{resPath}': {GodotFileAccess.GetOpenError()}");

            return new PluginIniRuntime(file.GetAsText());
        }
    }
}