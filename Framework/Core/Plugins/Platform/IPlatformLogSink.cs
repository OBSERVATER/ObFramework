using System;

namespace ObFramework.Core
{
    /// <summary>Engine-neutral log severity used by the platform log port.</summary>
    public enum EPlatformLogLevel
    {
        Verbose,
        Debug,
        Information,
        Warning,
        Error,
        Fatal
    }

    /// <summary>
    /// Thin platform log output port. Engine adapters implement it with their native logger and
    /// supply the implementation to <see cref="PluginApplication"/> before startup; plugins such as
    /// Diagnostics consume it through <see cref="IPluginContext.GetService{T}"/>.
    /// </summary>
    public interface IPlatformLogSink
    {
        void Write(EPlatformLogLevel level, string message, Exception? exception);
    }
}
