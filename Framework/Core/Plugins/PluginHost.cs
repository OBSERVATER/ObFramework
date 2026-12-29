using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ObFramework.Core.Plugins
{
    /// <summary>
    /// Runs plugins strictly in the order the caller supplied. The CLI plugin graph sorts
    /// manifest.json dependencies and loadOrder before constructing the array, so the host performs
    /// no ordering of its own: Init runs in array order and Stop runs in reverse order.
    /// </summary>
    public sealed class PluginHost
    {
        private enum HostState { Created, Starting, Ready, Stopping, Closed, Failed }

        private readonly List<PluginDescriptor> _plugins = new List<PluginDescriptor>();
        private readonly Dictionary<Type, PluginDescriptor> _byType = new Dictionary<Type, PluginDescriptor>();
        private readonly PluginPlatformServices _services;
        private readonly CancellationTokenSource _shutdown = new CancellationTokenSource();
        private readonly object _lifecycle = new object();
        private volatile HostState _state;
        private volatile bool _stopRequested;
        private Task? _startTask;
        private Task? _stopTask;

        public IPluginContext Context { get; }

        public PluginHost(params IPlugin[] plugins) : this(new PluginPlatformServices(), plugins)
        {
        }

        public PluginHost(PluginPlatformServices services, params IPlugin[] plugins)
        {
            _services = services ?? throw new ArgumentNullException(nameof(services));
            if (plugins == null)
                throw new ArgumentNullException(nameof(plugins));

            foreach (var plugin in plugins)
                _plugins.Add(new PluginDescriptor(plugin ?? throw new ArgumentException("Plugin list contains null.", nameof(plugins))));

            Context = new PluginContext(this, null);
        }

        public Task StartAsync(CancellationToken ct = default)
        {
            var pending = new TaskCompletionSource<Task>();
            lock (_lifecycle)
            {
                if (_state != HostState.Created || _stopRequested)
                    throw new InvalidOperationException("PluginHost can only be started once.");

                _state = HostState.Starting;
                _startTask = pending.Task.Unwrap();
            }
            // Publish before callbacks, but run them outside the lock. Synchronous startup
            // must still admit application work immediately.
            pending.SetResult(StartCoreAsync(ct));
            return _startTask;
        }

        public Task StopAsync()
        {
            TaskCompletionSource<Task> pending;
            lock (_lifecycle)
            {
                if (_stopTask != null)
                    return _stopTask;

                _stopRequested = true;
                pending = new TaskCompletionSource<Task>();
                _stopTask = pending.Task.Unwrap();
            }
            pending.SetResult(StopCoreAsync());
            return _stopTask;
        }

        internal sealed class PluginContext : IPluginContext
        {
            private readonly PluginHost _host;
            private readonly PluginDescriptor? _owner;

            internal PluginContext(PluginHost host, PluginDescriptor? owner)
            {
                _host = host;
                _owner = owner;
            }

            internal void EnsureReady()
            {
                if (_owner != null || _host._state != HostState.Ready || _host._stopRequested)
                    throw new InvalidOperationException("Plugin context is not ready or has been closed.");
            }

            public T Get<T>() where T : class
            {
                if (_owner == null)
                    EnsureReady();
                else if (!_owner.Entered)
                    throw new InvalidOperationException("Plugin lifecycle context is not active.");

                if (!_host.TryResolve(typeof(T), out var provider))
                    throw new InvalidOperationException($"Plugin {typeof(T).FullName} is not enabled.");

                if (_owner != null && provider != _owner && !provider.Ready)
                    throw new InvalidOperationException(
                        $"Plugin {typeof(T).FullName} is not ready for {_owner.Plugin.GetType().FullName}. Check manifest.json dependencies or loadOrder.");

                return (T)(object)provider.Plugin;
            }

            public bool TryGet<T>(out T plugin) where T : class
            {
                plugin = null!;
                if (_owner == null ? _host._state != HostState.Ready || _host._stopRequested : !_owner.Entered)
                    return false;
                if (!_host.TryResolve(typeof(T), out var provider) || (!provider.Ready && provider != _owner))
                    return false;

                plugin = (T)(object)provider.Plugin;
                return true;
            }

            public T? GetService<T>() where T : class => _host._services.Get<T>();
        }

        private bool TryResolve(Type contract, out PluginDescriptor provider)
        {
            if (_byType.TryGetValue(contract, out provider!))
                return true;

            // Unclassified interfaces retain the established first-provider behavior.
            foreach (var descriptor in _plugins)
            {
                if (contract.IsInstanceOfType(descriptor.Plugin))
                {
                    provider = descriptor;
                    return true;
                }
            }

            provider = null!;
            return false;
        }

        private void RegisterContract(Type contract, PluginDescriptor owner)
        {
            if (contract == null || !contract.IsInterface || !contract.IsInstanceOfType(owner.Plugin))
                throw new InvalidOperationException($"Invalid plugin contract {contract} on {owner.Plugin.GetType()}.");
            foreach (var candidate in _plugins)
                if (candidate != owner && contract.IsInstanceOfType(candidate.Plugin))
                    throw new InvalidOperationException(
                        $"Ambiguous plugin contract {contract.FullName}: {owner.Plugin.GetType()} and {candidate.Plugin.GetType()}.");
            _byType[contract] = owner;
        }

        private async Task StartCoreAsync(CancellationToken ct)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _shutdown.Token);
            try
            {
                linked.Token.ThrowIfCancellationRequested();

                foreach (var descriptor in _plugins)
                {
                    if (!_byType.TryAdd(descriptor.Plugin.GetType(), descriptor))
                        throw new InvalidOperationException($"Duplicate plugin {descriptor.Plugin.GetType().FullName}.");

                    descriptor.Context = new PluginContext(this, descriptor);
                }

                foreach (var descriptor in _plugins)
                {
                    if (descriptor.Plugin is IFrameClock)
                        RegisterContract(typeof(IFrameClock), descriptor);
                    if (descriptor.Plugin is IPluginWithContract provider)
                        RegisterContract(provider.Contract, descriptor);
                }

                foreach (var descriptor in _plugins)
                {
                    linked.Token.ThrowIfCancellationRequested();
                    descriptor.Entered = true;
                    await descriptor.Plugin.InitAsync(descriptor.Context, linked.Token);
                    descriptor.Ready = true;
                }

                linked.Token.ThrowIfCancellationRequested();
                _state = HostState.Ready;
            }
            catch (Exception error)
            {
                var cleanupErrors = await CleanupAsync();
                _state = HostState.Failed;
                if (cleanupErrors.Count > 0)
                    error.Data["PluginCleanupErrors"] = new AggregateException(cleanupErrors);
                throw;
            }
        }

        private async Task StopCoreAsync()
        {
            var errors = new List<Exception>();
            try
            {
                try { _shutdown.Cancel(); }
                catch (Exception error) { errors.Add(error); }

                if (_startTask != null)
                {
                    try { await _startTask; }
                    catch (Exception)
                    {
                        // ignored
                    }
                }

                _state = HostState.Stopping;
                errors.AddRange(await CleanupAsync());
            }
            catch (Exception error) { errors.Add(error); }
            finally
            {
                _state = HostState.Closed;
                _shutdown.Dispose();
            }

            if (errors.Count > 0)
                throw new AggregateException("Plugin shutdown failed.", errors);
        }

        private async Task<List<Exception>> CleanupAsync()
        {
            var errors = new List<Exception>();
            for (int i = _plugins.Count - 1; i >= 0; i--)
            {
                var descriptor = _plugins[i];
                if (!descriptor.Entered)
                    continue;

                try { await descriptor.Plugin.StopAsync(descriptor.Context); }
                catch (Exception error) { errors.Add(error); }
                finally
                {
                    descriptor.Ready = false;
                    descriptor.Entered = false;
                }
            }
            return errors;
        }
    }
}
