using System;
using System.Threading;
using System.Threading.Tasks;
using ObFramework.Core.Plugins;
using ObFramework.Plugins.Resource.Handle;

namespace ObFramework.Plugins.Resource
{
    public abstract class AResourcePlugin : IPluginWithContract, IResourceService
    {
        Type IPluginWithContract.Contract => typeof(IResourceService);
        private IAssetManager? _manager;
        private IAssetManager Manager => _manager ?? throw new InvalidOperationException("Resource plugin is not initialized.");

        protected abstract void ConfigureBackend(IPluginContext plugins);

        /// <summary>Install one backend during initialization. The caller retains ownership of the adapter.</summary>
        protected void UseAdapter<TNativeHandle>(IAssetAdapter<TNativeHandle> adapter)
        {
            if (_manager != null)
                throw new InvalidOperationException("Resource backend already configured.");
            _manager = new AssetManager<TNativeHandle>(adapter);
        }

        public IHandle LoadAsset<T>(string location) where T : class => Manager.LoadAsset<T>(location);
        public Task<IHandle> LoadAssetAsync<T>(string location, CancellationToken ct = default) where T : class => Manager.LoadAssetAsync<T>(location, ct);
        public Task<RawFileHandle> LoadRawFileAsync(string location, CancellationToken ct = default) => Manager.LoadRawFileAsync(location, ct);

        Task IPlugin.InitAsync(IPluginContext plugins, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            ConfigureBackend(plugins);
            if (_manager == null)
                throw new InvalidOperationException("Resource backend must call UseAdapter during initialization.");
            return Task.CompletedTask;
        }
        Task IPlugin.StopAsync(IPluginContext plugins) => _manager?.StopAsync() ?? Task.CompletedTask;
    }
}
