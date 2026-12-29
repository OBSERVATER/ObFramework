using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MessagePack;

namespace ObFramework.Plugins.Communication
{
    public interface IMessage
    {
        /// <summary>Stable protocol identifier, independent of the CLR type name.</summary>
        string MessageId { get; }
    }

    public interface IRequest<TResponse> : IMessage { }

    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class MessageHandlerAttribute : Attribute { }

    internal sealed class MissingRouteException : KeyNotFoundException
    {
        internal MissingRouteException(string id) : base($"No matching handler for '{id}'.") { }
    }

    /// <summary>One local set of message routes. Registrations are never shared implicitly.</summary>
    public sealed class CommunicationHandlers
    {
        private delegate Task<byte[]> Handler(byte[] payload, CancellationToken ct);
        private readonly Dictionary<string, (bool IsCall, Handler Invoke)> _routes = new(StringComparer.Ordinal);

        public void On<T>(string id, Func<T, CancellationToken, Task> handler) where T : IMessage
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            Add(id, false, async (payload, ct) =>
            {
                await handler(Read<T>(id, payload), ct).ConfigureAwait(false);
                return Array.Empty<byte>();
            });
        }

        public void On<T, R>(string id, Func<T, CancellationToken, Task<R>> handler) where T : IRequest<R>
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            Add(id, true, async (payload, ct) =>
            {
                var response = await handler(Read<T>(id, payload), ct).ConfigureAwait(false);
                return MessagePackSerializer.Serialize(response);
            });
        }

        private static T Read<T>(string id, byte[] payload) where T : IMessage
        {
            var message = MessagePackSerializer.Deserialize<T>(payload);
            if (message == null || message.MessageId != id)
                throw new InvalidOperationException("Message identity does not match the registered route.");
            return message;
        }

        private void Add(string id, bool isCall, Handler handler)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Message ID is required.", nameof(id));
            lock (_routes)
            {
                if (!_routes.TryAdd(id, (isCall, handler)))
                    throw new InvalidOperationException($"A handler is already registered for '{id}'.");
            }
        }

        internal Task<byte[]> Dispatch(string id, byte[] payload, bool isCall, CancellationToken ct)
        {
            (bool IsCall, Handler Invoke) route;
            lock (_routes)
            {
                if (!_routes.TryGetValue(id, out route) || route.IsCall != isCall)
                    throw new MissingRouteException(id);
            }
            ct.ThrowIfCancellationRequested();
            return route.Invoke(payload, ct);
        }
    }
}
