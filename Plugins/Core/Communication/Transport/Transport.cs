using System;
using System.Threading;
using System.Threading.Tasks;
using MessagePack;
using MessagePipe;
using MessagePipe.Interprocess;
using MessagePipe.Interprocess.Workers;
using Microsoft.Extensions.DependencyInjection;
using VContainer;
using Key = MessagePack.KeyAttribute;

namespace ObFramework.Plugins.Communication
{
    // MessagePipe routes RPC by the two CLR full names. Only this fixed pair crosses
    // that boundary. Business messages are identified by Route, never by their CLR name.
    [MessagePackObject]
    internal sealed class TransportRequest
    {
        [Key(0)] public string Route { get; set; } = string.Empty;
        [Key(1)] public byte[] Body { get; set; } = Array.Empty<byte>();
        [Key(2)] public bool IsCall { get; set; }
    }

    [MessagePackObject]
    internal sealed class TransportReply
    {
        public const int Missing = 1;
        public const int Failed = 2;

        [Key(0)] public int Error { get; set; }
        [Key(1)] public byte[] Body { get; set; } = Array.Empty<byte>();
    }

    internal sealed class Transport : IDisposable
    {
        private readonly IObjectResolver _services;
        private readonly CancellationTokenSource _stopping = new();
        private readonly IRemoteRequestHandler<TransportRequest, TransportReply>? _remote;
        private readonly object _gate = new();
        private int _active;
        private bool _disposed;

        public static Transport Listen(int port, Func<string, byte[], bool, CancellationToken, Task<byte[]>> dispatch)
            => new(port, dispatch ?? throw new ArgumentNullException(nameof(dispatch)));

        public static Transport Connect(int port) => new(port, null);

        private Transport(int port, Func<string, byte[], bool, CancellationToken, Task<byte[]>>? dispatch)
        {
            if (port < 1 || port > 65535) throw new ArgumentOutOfRangeException(nameof(port));
            var services = new ContainerBuilder();
            var options = new MessagePipeInterprocessTcpOptions("127.0.0.1", port)
            {
                HostAsServer = dispatch != null,
                // The default logger writes exception details to stdout, including in CLI JSON mode.
                UnhandledErrorHandler = (_, _) => { }
            };
            services.Register(resolver => new TcpWorker(new WorkerScope(resolver), options, new IgnorePubSub()),
                Lifetime.Singleton);
            if (dispatch != null)
            {
                // MessagePipe requires this process-wide metadata entry for the fixed envelope pair.
                // The scoped handler and its endpoint are held only by this listener's VContainer.
                AsyncRequestHandlerRegistory.Add(typeof(TransportRequest), typeof(TransportReply), typeof(Router));
                var endpoint = new Endpoint(dispatch, _stopping.Token);
                services.Register<IAsyncRequestHandler<TransportRequest, TransportReply>>(
                    _ => new Router(endpoint), Lifetime.Scoped);
            }

            _services = services.Build();
            try
            {
                if (dispatch != null)
                    Bind();
                else
                    _remote = new TcpRemoteRequestHandler<TransportRequest, TransportReply>(_services.Resolve<TcpWorker>());
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void Bind()
        {
            // Bind synchronously to report port conflicts. The worker's AcceptAsync captures
            // the ambient context, but only an engine adapter should schedule work on its UI thread.
            var context = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(null);
                _services.Resolve<TcpWorker>();
            }
            finally { SynchronizationContext.SetSynchronizationContext(context); }
        }

        public async Task<byte[]> Invoke(string route, byte[] body, bool isCall, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            CancellationTokenSource lifetime;
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(Transport));
                if (_remote == null) throw new InvalidOperationException("A listener cannot initiate a request.");
                lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, _stopping.Token);
                _active++;
            }

            // MessagePipe connects synchronously on first invocation. Stop waiting immediately on
            // cancellation, but retain the worker until the socket operation actually returns.
            var completion = new TaskCompletionSource<TransportReply>(TaskCreationOptions.RunContinuationsAsynchronously);
            var token = lifetime.Token;
            using var registration = token.Register(() => completion.TrySetCanceled(token));
            _ = Task.Run(async () =>
            {
                try
                {
                    var request = new TransportRequest { Route = route, Body = body, IsCall = isCall };
                    completion.TrySetResult(await _remote.InvokeAsync(request, token).ConfigureAwait(false));
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    completion.TrySetCanceled(token);
                }
                catch (Exception)
                {
                    completion.TrySetException(new InvalidOperationException("Communication transport failed."));
                }
                finally
                {
                    lifetime.Dispose();
                    lock (_gate)
                    {
                        if (--_active == 0 && _disposed) _services.Dispose();
                    }
                }
            });

            var reply = await completion.Task.ConfigureAwait(false);
            return reply.Error switch
            {
                0 => reply.Body,
                TransportReply.Missing => throw new InvalidOperationException("No handler registered for this route."),
                _ => throw new InvalidOperationException("Remote handler failed.")
            };
        }

        public void Dispose()
        {
            bool release;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                release = _active == 0;
            }

            try { _stopping.Cancel(); }
            finally
            {
                _stopping.Dispose();
                if (release) _services.Dispose();
            }
        }

        // TcpWorker asks IServiceScopeFactory for one request scope per incoming envelope.
        // Only the fixed handler is exposed. No business services or process-wide provider.
        private sealed class WorkerScope : IServiceProvider, IServiceScopeFactory, IServiceScope
        {
            private readonly IObjectResolver _resolver;
            internal WorkerScope(IObjectResolver resolver) => _resolver = resolver;
            public IServiceProvider ServiceProvider => this;
            public IServiceScope CreateScope() => new WorkerScope(_resolver.CreateScope());
            public object? GetService(Type type)
            {
                if (type == typeof(IServiceScopeFactory)) return this;
                // MessagePipe selects the first matching interface. Mono can enumerate
                // the inherited Core interface before the derived handler interface.
                if (type == typeof(IAsyncRequestHandlerCore<TransportRequest, TransportReply>))
                    type = typeof(IAsyncRequestHandler<TransportRequest, TransportReply>);
                return type == typeof(IAsyncRequestHandler<TransportRequest, TransportReply>) &&
                       _resolver.TryResolve(type, out var handler) ? handler : null;
            }
            public void Dispose() => _resolver.Dispose();
        }

        // Both Send and Call use acknowledged RPC. Incoming pub/sub frames have no local target.
        private sealed class IgnorePubSub : IAsyncPublisher<IInterprocessKey, IInterprocessValue>
        {
            public void Publish(IInterprocessKey key, IInterprocessValue value, CancellationToken ct) { }
            public ValueTask PublishAsync(IInterprocessKey key, IInterprocessValue value, CancellationToken ct) => default;
            public ValueTask PublishAsync(IInterprocessKey key, IInterprocessValue value,
                AsyncPublishStrategy strategy, CancellationToken ct) => default;
        }

        private sealed class Endpoint
        {
            internal readonly Func<string, byte[], bool, CancellationToken, Task<byte[]>> Dispatch;
            internal readonly CancellationToken Stopping;

            internal Endpoint(Func<string, byte[], bool, CancellationToken, Task<byte[]>> dispatch, CancellationToken stopping)
                => (Dispatch, Stopping) = (dispatch, stopping);
        }

        private sealed class Router : IAsyncRequestHandler<TransportRequest, TransportReply>
        {
            private readonly Endpoint _endpoint;

            public Router(Endpoint endpoint) => _endpoint = endpoint;

            public async ValueTask<TransportReply> InvokeAsync(TransportRequest request, CancellationToken cancellationToken = default)
            {
                // MessagePipe would otherwise send Exception.ToString() to the caller.
                try
                {
                    _endpoint.Stopping.ThrowIfCancellationRequested();
                    var body = await _endpoint.Dispatch(request.Route, request.Body, request.IsCall, _endpoint.Stopping)
                        .ConfigureAwait(false);
                    return new TransportReply { Body = body };
                }
                catch (MissingRouteException) { return new TransportReply { Error = TransportReply.Missing }; }
                catch (Exception) { return new TransportReply { Error = TransportReply.Failed }; }
            }
        }
    }
}
