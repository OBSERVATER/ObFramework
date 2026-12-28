using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ObFramework.Core.Plugins
{
    public interface IPlugin
    {
        Task InitAsync(IPluginContext plugins, CancellationToken ct);
        Task StopAsync(IPluginContext plugins);
    }

    /// <summary>Declares the single-provider contract that the host validates before initialization.</summary>
    public interface IPluginWithContract : IPlugin
    {
        System.Type Contract { get; }
    }

    /// <summary>
    /// Plugin lifecycle context. Plugins resolve other enabled plugins (or a contract interface a
    /// plugin implements, such as <see cref="IFrameClock"/>) and host-supplied platform services.
    /// </summary>
    public interface IPluginContext
    {
        /// <summary>Resolves an enabled plugin by its concrete type or by a contract it implements.</summary>
        T Get<T>() where T : class;

        /// <summary>Resolves an enabled plugin without throwing when it is not part of the host.</summary>
        bool TryGet<T>(out T plugin) where T : class;

        /// <summary>
        /// Resolves a host-supplied platform port. Returns null when the adapter did not provide one;
        /// callers must fall back to engine-neutral defaults.
        /// </summary>
        T? GetService<T>() where T : class;
    }

    /// <summary>
    /// Optional configuration contract. A plugin that receives its runtime parameters from
    /// plugins.ini implements this interface; the generated registry calls <see cref="Configure"/>
    /// with the merged default and existing ini values.
    /// </summary>
    public interface IPluginCanConfig
    {
        void Configure(IReadOnlyDictionary<string,string> content);
    }
}
