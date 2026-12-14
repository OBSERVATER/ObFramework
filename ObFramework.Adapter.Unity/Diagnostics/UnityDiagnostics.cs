using System.IO;
using ObFramework.Core;
using ObFramework.Core.Plugins.Platform;
using UnityEngine;

namespace ObFramework.Adapter.Unity.Diagnostics
{
    /// <summary>Supplies the Unity log output port and per-user paths during host startup.</summary>
    public static class UnityDiagnostics
    {
        public static IPlatformLogSink CreateLogSink() => new UnityLogSink();

        public static IPlatformPaths CreatePlatformPaths() => new UnityPlatformPaths();
    }

    /// <summary>Unity per-user directory port.</summary>
    public sealed class UnityPlatformPaths : IPlatformPaths
    {
        public string BaseDirectory => Path.Combine(Application.persistentDataPath, "ObFramework");
    }
}
