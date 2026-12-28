using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using ObFramework.Core.Plugins;

namespace ObFramework.Plugins.UI
{
    /// <summary>
    /// UI plugin facade. Every public operation is expressed in business View types; engine VC and
    /// adapter details stay behind <see cref="IUIAdapter"/>.
    /// </summary>
    public abstract class AUIPlugin : IPlugin, IPluginCanConfig
    {
        private IUIAdapter? _adapter;
        private int _cacheCapacity = 10;
        private UIManager? _manager;
        private UIManager Manager => _manager ?? throw new ObjectDisposedException(nameof(AUIPlugin), "UI plugin is not running.");

        protected AUIPlugin() : this(new UIViewRegistry()) { }

        protected AUIPlugin(UIViewRegistry registry)
            => Registry = registry ?? throw new ArgumentNullException(nameof(registry));

        /// <summary>Pass this registry to GeneratedUIRegistry.RegisterAll before opening views.</summary>
        public UIViewRegistry Registry { get; }

        protected abstract IUIAdapter CreateAdapter(IPluginContext plugins);
        protected virtual bool OwnsAdapter => true;
        protected virtual Task InitializeAdapterAsync(IUIAdapter adapter, CancellationToken ct) => Task.CompletedTask;
        protected virtual Task ShutdownAdapterAsync(IUIAdapter adapter) => Task.CompletedTask;

        public void Configure(IReadOnlyDictionary<string, string> content)
        {
            if (content == null) throw new ArgumentNullException(nameof(content));
            foreach (var pair in content)
            {
                if (!string.Equals(pair.Key, "CacheCapacity", StringComparison.OrdinalIgnoreCase)) continue;
                if (!int.TryParse(pair.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var capacity) || capacity < 1)
                    throw new FormatException($"Invalid CacheCapacity '{pair.Value}' for plugin 'obf.ui'.");
                _cacheCapacity = capacity;
            }
        }

        public Task<T?> OpenAsync<T>(EUIOpenMode mode = EUIOpenMode.Single, IUIData? data = null, CancellationToken cancellationToken = default) where T : AUIView
            => Manager.OpenAsync<T>(mode, data, cancellationToken);
        public bool TryGet<T>(out T? view) where T : AUIView => Manager.TryGet(out view);
        public bool Close(AUIView? view) => Manager.Close(view);
        public bool Close<T>() where T : AUIView => Manager.Close<T>();
        public int CloseAll<T>() where T : AUIView => Manager.CloseAll<T>();
        public void Push<T>(T view) where T : AUIView => Manager.Push(view);
        public Task<T?> Pop<T>() where T : AUIView => Manager.Pop<T>();

        async Task IPlugin.InitAsync(IPluginContext plugins, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            _adapter = CreateAdapter(plugins) ?? throw new InvalidOperationException("UI adapter factory returned null.");
            _manager = new UIManager(_adapter, _cacheCapacity);
            await InitializeAdapterAsync(_adapter, ct);
            ct.ThrowIfCancellationRequested();
        }

        async Task IPlugin.StopAsync(IPluginContext plugins)
        {
            var errors = new List<Exception>();
            if (_manager != null)
            {
                try { await _manager.StopAsync(); }
                catch (Exception error) { errors.Add(error); }
            }
            if (_adapter != null)
            {
                try { await ShutdownAdapterAsync(_adapter); }
                catch (Exception error) { errors.Add(error); }
                if (OwnsAdapter && _adapter is IDisposable disposable)
                {
                    try { disposable.Dispose(); }
                    catch (Exception error) { errors.Add(error); }
                }
            }
            _manager?.Dispose();
            _manager = null;
            _adapter = null;
            if (errors.Count > 0)
                throw new AggregateException("UI plugin shutdown failed.", errors);
        }
    }
}
