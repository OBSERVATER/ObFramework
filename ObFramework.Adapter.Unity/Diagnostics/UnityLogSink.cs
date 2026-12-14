using System;
using ObFramework.Core;
using ObFramework.Core.Plugins.Platform;
using UnityEngine;

namespace ObFramework.Adapter.Unity.Diagnostics
{
    /// <summary>Unity implementation of the engine-neutral platform log port.</summary>
    public sealed class UnityLogSink : IPlatformLogSink
    {
        public void Write(EPlatformLogLevel level, string message, Exception? exception)
        {
            if (exception != null)
                message = message + "\n" + exception;

            switch (level)
            {
                case EPlatformLogLevel.Warning:
                    Debug.LogWarning(message);
                    break;
                case EPlatformLogLevel.Error:
                case EPlatformLogLevel.Fatal:
                    Debug.LogError(message);
                    break;
                default:
                    Debug.Log(message);
                    break;
            }
        }
    }
}
