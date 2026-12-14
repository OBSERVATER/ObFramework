using System;
using ObFramework.Core;
using ObFramework.Core.Plugins.Platform;
using UnrealSharp.Log;

namespace ObFramework.Adapter.UnrealSharp.Diagnostics
{
    [CustomLog]
    public static partial class ObFLog
    {
    }

    /// <summary>UnrealSharp implementation of the engine-neutral platform log port.</summary>
    public sealed class UnrealLogSink : IPlatformLogSink
    {
        public void Write(EPlatformLogLevel level, string message, Exception? exception)
        {
            if (exception != null)
                message = message + "\n" + exception;

            switch (level)
            {
                case EPlatformLogLevel.Warning:
                    ObFLog.LogWarning(message);
                    break;
                case EPlatformLogLevel.Error:
                case EPlatformLogLevel.Fatal:
                    ObFLog.LogError(message);
                    break;
                default:
                    ObFLog.Log(message);
                    break;
            }
        }
    }
}
