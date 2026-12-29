using System;
using System.Threading;
using System.Threading.Tasks;
using MessagePack;

namespace ObFramework.Plugins.Communication
{
    /// <summary>One reusable loopback client. Cancellation stops waiting locally.</summary>
    public sealed class CommunicationConnection : IDisposable
    {
        private readonly TimeSpan _timeout;
        private readonly Action<IDisposable>? _release;
        private Transport? _transport;

        public CommunicationConnection(int port, TimeSpan? timeout = null) : this(port, timeout, null) { }

        internal CommunicationConnection(int port, TimeSpan? timeout, Action<IDisposable>? release)
        {
            if (port < 1 || port > 65535) throw new ArgumentOutOfRangeException(nameof(port));
            _timeout = timeout ?? TimeSpan.FromSeconds(5);
            if (_timeout.TotalMilliseconds < 1 || _timeout.TotalMilliseconds > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(timeout));
            _release = release;
            _transport = Transport.Connect(port);
        }

        /// <summary>Waits for the remote handler to finish without returning a business response.</summary>
        public async Task Send<T>(T message, CancellationToken ct = default) where T : IMessage
        {
            Validate(message, ct);
            await Invoke(message.MessageId, MessagePackSerializer.Serialize(message), false, ct).ConfigureAwait(false);
        }

        /// <summary>Uses the concrete request type. Prefer the two-type overload for generated clients.</summary>
        public async Task<R> Call<R>(IRequest<R> request, CancellationToken ct = default)
        {
            Validate(request, ct);
            var payload = MessagePackSerializer.Serialize(request.GetType(), request);
            var result = await Invoke(request.MessageId, payload, true, ct).ConfigureAwait(false);
            return MessagePackSerializer.Deserialize<R>(result);
        }

        /// <summary>Statically binds both request and response serializers.</summary>
        public async Task<R> Call<T, R>(T request, CancellationToken ct = default) where T : IRequest<R>
        {
            Validate(request, ct);
            var result = await Invoke(request.MessageId, MessagePackSerializer.Serialize(request), true, ct)
                .ConfigureAwait(false);
            return MessagePackSerializer.Deserialize<R>(result);
        }

        private void Validate(IMessage message, CancellationToken ct)
        {
            if (_transport == null) throw new ObjectDisposedException(nameof(CommunicationConnection));
            if (message == null) throw new ArgumentNullException(nameof(message));
            if (string.IsNullOrWhiteSpace(message.MessageId))
                throw new ArgumentException("Message ID is required.", nameof(message));
            ct.ThrowIfCancellationRequested();
        }

        private async Task<byte[]> Invoke(string id, byte[] payload, bool isCall, CancellationToken ct)
        {
            var transport = Volatile.Read(ref _transport) ?? throw new ObjectDisposedException(nameof(CommunicationConnection));
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(_timeout);
            try
            {
                return await transport.Invoke(id, payload, isCall, deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested && deadline.IsCancellationRequested)
            {
                throw new TimeoutException($"Communication timed out waiting for '{id}'.", ex);
            }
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
