namespace ObFramework.Core.Plugins.Platform
{
    /// <summary>
    /// Thin engine path port. Adapters supply the writable per-user directory so plugins never hard
    /// code an engine location; a null implementation falls back to the application base directory.
    /// </summary>
    public interface IPlatformPaths
    {
        /// <summary>Writable per-user directory for logs, saves and caches.</summary>
        string BaseDirectory { get; }
    }
}
