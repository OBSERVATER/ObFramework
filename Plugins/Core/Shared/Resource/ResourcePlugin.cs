using System;
using System.Threading;
using System.Threading.Tasks;
using ObFramework.Core.Plugins;
using ObFramework.Plugins.Core.Shared.Resource.Handle;

namespace ObFramework.Plugins.Core.Shared.Resource
{
    public class ResourcePlugin : IPlugin
    {
        private readonly Func<IAssetManager> _createManager;
        private IAssetManager? _manager;
        private IAssetManager Manager => _manager ?? throw new InvalidOperationException("Resource plugin is not initialized.");

        private ResourcePlugin(Func<IAssetManager> createManager) => _createManager = createManager;

        /// <summary>
        /// Reuses another plugin's manager factory. Engine plugin assemblies expose an engine-bound
        /// <see cref="Create{TNativeHandle}"/> result through this constructor without naming the
        /// engine's native handle type here.
        /// </summary>
        protected ResourcePlugin(ResourcePlugin source)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            _createManager = source._createManager;
        }

        public static ResourcePlugin Create<TNativeHandle>(IAssetAdapter<TNativeHandle> adapter)
        {
            if (adapter == null)
                throw new ArgumentNullException(nameof(adapter));
            return new ResourcePlugin(() => new AssetManager<TNativeHandle>(adapter));
        }

        public IHandle LoadAsset<T>(string location) where T : class => Manager.LoadAsset<T>(location);
        public Task<IHandle> LoadAssetAsync<T>(string location, CancellationToken ct = default) where T : class => Manager.LoadAssetAsync<T>(location, ct);
        public Task<RawFileHandle> LoadRawFileAsync(string location, CancellationToken ct = default) => Manager.LoadRawFileAsync(location, ct);

        Task IPlugin.InitAsync(IPluginContext plugins, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            _manager = _createManager();
            return Task.CompletedTask;
        }
        Task IPlugin.StopAsync(IPluginContext plugins) => _manager?.StopAsync() ?? Task.CompletedTask;
    }
}
