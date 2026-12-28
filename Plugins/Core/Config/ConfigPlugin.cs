using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ObFramework.Core.Plugins;
using ObFramework.Plugins.Resource;

using ObFramework.Integrated.Config;

namespace ObFramework.Plugins.Config
{
    public interface IConfigService
    {
        IReadOnlyList<T> Get<T>() where T : class, IConfig;
        T? Get<T>(int id) where T : class, IConfig;
    }

    /// <summary>
    /// Engine-neutral configuration plugin. It reads the game's config catalog through the
    /// constructor (manual wiring) or a host platform service, and needs a resource plugin only when
    /// the catalog points at files.
    /// </summary>
    public sealed class ConfigPlugin : IPluginWithContract, IConfigService
    {
        Type IPluginWithContract.Contract => typeof(IConfigService);
        private IConfigCatalog? _catalog;
        private ConfigManager? _manager;
        private ConfigManager Manager => _manager ?? throw new InvalidOperationException("Config plugin is not initialized.");

        /// <summary>Manifest entry point. The catalog comes from <see cref="IConfigCatalog"/> platform service when present.</summary>
        public ConfigPlugin()
        {
        }

        public ConfigPlugin(IConfigCatalog catalog) => _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        public Task LoadAllAsync(IConfigCatalog catalog, CancellationToken ct = default) => Manager.LoadAllAsync(catalog, ct);
        public T GetTables<T>() where T : class => Manager.GetTables<T>();
        public IReadOnlyList<T> Get<T>() where T : class, IConfig => Manager.Get<T>();
        public T? Get<T>(int id) where T : class, IConfig => Manager.Get<T>(id);

        Task IPlugin.InitAsync(IPluginContext plugins, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            plugins.TryGet<IResourceService>(out var resources);
            var catalog = _catalog ?? plugins.GetService<IConfigCatalog>();
            _manager = new ConfigManager(resources);
            return catalog == null ? Task.CompletedTask : _manager.LoadAllAsync(catalog, ct);
        }

        Task IPlugin.StopAsync(IPluginContext plugins) => _manager?.StopAsync() ?? Task.CompletedTask;
    }
}
