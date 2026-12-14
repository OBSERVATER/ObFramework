using System;
using Godot;
using ObFramework.Core;
using ObFramework.Core.Plugins.Platform;

namespace ObFramework.Adapter.Godot.Diagnostics
{
    /// <summary>Godot implementation of the engine-neutral platform log port.</summary>
    public sealed class GodotLogSink : IPlatformLogSink
    {
        public void Write(EPlatformLogLevel level, string message, Exception? exception)
        {
            if (exception != null)
                message = message + "\n" + exception;

            switch (level)
            {
                case EPlatformLogLevel.Error:
                case EPlatformLogLevel.Fatal:
                    GD.PushError(message);
                    break;
                case EPlatformLogLevel.Warning:
                    GD.PushWarning(message);
                    break;
                default:
                    GD.Print(message);
                    break;
            }
        }
    }
}
