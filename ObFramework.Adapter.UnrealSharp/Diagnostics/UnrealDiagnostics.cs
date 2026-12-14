using System.IO;
using ObFramework.Core;
using ObFramework.Core.Plugins.Platform;
using UnrealSharp.UnrealSharpUtilities;

namespace ObFramework.Adapter.UnrealSharp.Diagnostics;

/// <summary>Supplies the UnrealSharp log output port and project paths during host startup.</summary>
public static class UnrealDiagnostics
{
    public static IPlatformLogSink CreateLogSink() => new UnrealLogSink();

    public static IPlatformPaths CreatePlatformPaths() => new UnrealPlatformPaths();
}

/// <summary>UnrealSharp project Saved directory port.</summary>
public sealed class UnrealPlatformPaths : IPlatformPaths
{
    public string BaseDirectory => Path.GetFullPath(Path.Combine(
        UCSPathsBlueprintFunctionLibrary.PluginsDirectory, "..", "Saved"));
}
