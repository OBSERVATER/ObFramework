using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using ObFramework.Core.Plugins.Platform;
using System.Threading;
using System.Threading.Tasks;
using ObFramework.Core;
using ObFramework.Core.Plugins;
using ObFramework.Integrated.Save;

namespace ObFramework.Plugins.Save
{
    public sealed class SavePlugin : IPlugin, IPluginCanConfig
    {
        private readonly ISaveStore? _store;
        private int _version = 1;
        private string _directory = "Saves";
        private bool _requirePlatformStore;
        private readonly Dictionary<int, ISaveMigration>? _migrations;
        private SaveManager? _manager;
        private SaveManager Manager => _manager ?? throw new InvalidOperationException("Save plugin is not initialized.");

        /// <summary>Manifest entry point. Uses a file store beside the application unless the host supplies one.</summary>
        public SavePlugin()
        {
        }

        public SavePlugin(ISaveStore store, int version = 1, Dictionary<int, ISaveMigration>? migrations = null)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _version = version;
            _migrations = migrations == null ? null : new Dictionary<int, ISaveMigration>(migrations);
        }

        public void Configure(IReadOnlyDictionary<string, string> content)
        {
            if (content == null) throw new ArgumentNullException(nameof(content));
            if (content.TryGetValue("Storage", out var storage))
            {
                if (!string.Equals(storage, "File", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(storage, "Platform", StringComparison.OrdinalIgnoreCase))
                    throw new FormatException("obf.save Storage must be File or Platform.");
                _requirePlatformStore = string.Equals(storage, "Platform", StringComparison.OrdinalIgnoreCase);
            }
            if (content.TryGetValue("Version", out var raw))
            {
                if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var version) || version < 1)
                    throw new FormatException("obf.save Version must be a positive integer.");
                _version = version;
            }
            if (content.TryGetValue("Directory", out var directory))
            {
                if (string.IsNullOrWhiteSpace(directory) || directory.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                    throw new FormatException("Invalid obf.save Directory.");
                _directory = directory;
            }
        }

        public void Bind(IArchitecture architecture) => Manager.Bind(architecture);
        public Task UnbindAsync() => Manager.UnbindAsync();
        public Task LoadAsync(string slotId) => Manager.LoadAsync(slotId);
        public Task SaveAsync(string slotId) => Manager.SaveAsync(slotId);

        Task IPlugin.InitAsync(IPluginContext plugins, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var store = plugins.GetService<ISaveStore>() ?? _store;
            if (store == null)
            {
                if (_requirePlatformStore)
                    throw new InvalidOperationException("obf.save Storage=Platform requires an ISaveStore service.");
                store = new FileSaveStore(plugins.GetService<IPlatformPaths>()?.BaseDirectory ?? AppContext.BaseDirectory, _directory);
            }
            _manager = new SaveManager(store, _version, _migrations);
            return Task.CompletedTask;
        }
        Task IPlugin.StopAsync(IPluginContext plugins) => _manager?.StopAsync() ?? Task.CompletedTask;
    }
}
