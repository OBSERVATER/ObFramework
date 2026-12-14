using System;
using System.Collections.Generic;

namespace ObFramework.Core.Plugins
{
    /// <summary>
    /// Host-scoped platform services handed to plugins through <see cref="IPluginContext.GetService{T}"/>.
    /// The registry is instance-owned by <see cref="PluginApplication"/>; it is never a global static
    /// locator. Engine adapters add their port implementations during host startup, before the plugin
    /// host starts, and adding a service after startup is rejected.
    /// </summary>
    public sealed class PluginPlatformServices
    {
        private readonly Dictionary<Type, object> _services = new Dictionary<Type, object>();

        /// <summary>Registers one service instance by its declared contract type.</summary>
        public PluginPlatformServices Add<T>(T service) where T : class
        {
            if (service == null)
                throw new ArgumentNullException(nameof(service));

            if (!_services.TryAdd(typeof(T), service))
                throw new InvalidOperationException($"Platform service '{typeof(T).FullName}' is already registered.");

            return this;
        }

        /// <summary>Resolves a registered service, or null when the host did not provide one.</summary>
        public T? Get<T>() where T : class
            => _services.TryGetValue(typeof(T), out var service) ? service as T : null;

        /// <summary>True when the contract type is registered.</summary>
        public bool Contains<T>() where T : class => _services.ContainsKey(typeof(T));
    }
}
