using Godot;
using ObFramework.Core;
using ObFramework.Core.Plugins.Platform;

namespace ObFramework.Adapter.Godot.Diagnostics
{
    /// <summary>Supplies the Godot log output port and per-user paths during host startup.</summary>
    public static class GodotDiagnostics
    {
        public static IPlatformLogSink CreateLogSink() => new GodotLogSink();

        public static IPlatformPaths CreatePlatformPaths() => new GodotPlatformPaths();
    }

    /// <summary>Godot per-user directory port.</summary>
    public sealed class GodotPlatformPaths : IPlatformPaths
    {
        public string BaseDirectory => OS.GetUserDataDir();
    }
}
