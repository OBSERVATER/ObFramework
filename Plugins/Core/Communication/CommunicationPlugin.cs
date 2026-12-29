using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ObFramework.Core.Plugins;

namespace ObFramework.Plugins.Communication
{
    /// <summary>Owns only the listeners and connections explicitly created through this plugin.</summary>
    public sealed class CommunicationPlugin : IPlugin
    {
        private readonly object _gate = new();
        private HashSet<IDisposable>? _owned;

        public Task InitAsync(IPluginContext plugins, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (_gate)
            {
                if (_owned != null) throw new InvalidOperationException("Communication is already running.");
                _owned = new HashSet<IDisposable>();
            }
            return Task.CompletedTask;
        }

        public CommunicationConnection Connect(int port, TimeSpan? timeout = null)
            => Own(() => new CommunicationConnection(port, timeout, Release));

        public CommunicationServer Listen(int port, CommunicationHandlers handlers)
            => Own(() => new CommunicationServer(port, handlers, Release));

        private T Own<T>(Func<T> create) where T : IDisposable
        {
            lock (_gate)
            {
                if (_owned == null) throw new InvalidOperationException("Communication is not running.");
                var resource = create();
                _owned.Add(resource);
                return resource;
            }
        }

        private void Release(IDisposable resource)
        {
            lock (_gate) _owned?.Remove(resource);
        }

        public Task StopAsync(IPluginContext plugins)
        {
            HashSet<IDisposable>? resources;
            lock (_gate)
            {
                resources = _owned;
                _owned = null;
            }
            if (resources == null) return Task.CompletedTask;
            List<Exception>? failures = null;
            foreach (var resource in resources)
            {
                try { resource.Dispose(); }
                catch (Exception ex) { (failures ??= new List<Exception>()).Add(ex); }
            }
            return failures == null ? Task.CompletedTask : Task.FromException(new AggregateException(failures));
        }
    }

    public sealed class CommunicationServer : IDisposable
    {
        private Transport? _transport;
        private readonly Action<IDisposable>? _release;

        public CommunicationServer(int port, CommunicationHandlers handlers) : this(port, handlers, null) { }

        internal CommunicationServer(int port, CommunicationHandlers handlers, Action<IDisposable>? release)
        {
            if (port < 1 || port > 65535) throw new ArgumentOutOfRangeException(nameof(port));
            if (handlers == null) throw new ArgumentNullException(nameof(handlers));
            _release = release;
            _transport = Transport.Listen(port, handlers.Dispatch);
        }

        public void Dispose()
        {
            var transport = Interlocked.Exchange(ref _transport, null);
            if (transport == null) return;
            try { transport.Dispose(); }
            finally { _release?.Invoke(this); }
        }
    }
}
