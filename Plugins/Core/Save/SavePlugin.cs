using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ObFramework.Core;
using ObFramework.Core.Plugins;
using ObFramework.Integrated.Save;

namespace ObFramework.Plugins.Core.Save
{
    public sealed class SavePlugin : IPlugin
    {
        private readonly ISaveStore _store;
        private readonly int _version;
        private readonly Dictionary<int, ISaveMigration>? _migrations;
        private SaveManager? _manager;
        private SaveManager Manager => _manager ?? throw new InvalidOperationException("Save plugin is not initialized.");

        /// <summary>Manifest entry point. Uses a file store beside the application unless the host supplies one.</summary>
        public SavePlugin() : this(new FileSaveStore(AppContext.BaseDirectory))
        {
        }

        public SavePlugin(ISaveStore store, int version = 1, Dictionary<int, ISaveMigration>? migrations = null)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _version = version;
            _migrations = migrations == null ? null : new Dictionary<int, ISaveMigration>(migrations);
        }

        public void Bind(IArchitecture architecture) => Manager.Bind(architecture);
        public Task UnbindAsync() => Manager.UnbindAsync();
        public Task LoadAsync(string slotId) => Manager.LoadAsync(slotId);
        public Task SaveAsync(string slotId) => Manager.SaveAsync(slotId);

        Task IPlugin.InitAsync(IPluginContext plugins, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var store = plugins.GetService<ISaveStore>() ?? _store;
            _manager = new SaveManager(store, _version, _migrations);
            return Task.CompletedTask;
        }
        Task IPlugin.StopAsync(IPluginContext plugins) => _manager?.StopAsync() ?? Task.CompletedTask;
    }
}
