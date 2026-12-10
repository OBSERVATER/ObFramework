using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ObFramework.Core
{
    public interface IPlugin
    {
        Task InitAsync(IPluginContext plugins, CancellationToken ct);
        Task StopAsync(IPluginContext plugins);
    }

    public interface IPluginContext
    {
        T Get<T>() where T : class, IPlugin;
    }

    public interface IPluginCanConfig
    {
        void Configure(IReadOnlyDictionary<string,string> content);
    }
}
