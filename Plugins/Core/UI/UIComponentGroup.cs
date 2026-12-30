using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ObFramework.Core;
using ObFramework.Plugins.UI.Controls;

namespace ObFramework.Plugins.UI
{
    /// <summary>Native component or window that can host explicit child bindings.</summary>
    public interface IUIComponent : IController
    {
        UIComponentGroup Components { get; }
    }

    /// <summary>
    /// Main-thread display lifetime for composed children. A custom host can drive this directly.
    /// Do not add native children already managed by an engine binding runtime.
    /// </summary>
    public sealed class UIComponentGroup : IDisposable
    {
        private static readonly ConditionalWeakTable<IGeneratedUIBinding, UIComponentGroup> Parents = new();
        private readonly IController _owner;
        private readonly List<UIComponentBinding> _children = new();
        // Keep the current traversal stable if user callbacks mutate the group.
        private UIComponentBinding[]? _snapshot;
        private UIComponentBinding[] Snapshot => _snapshot ??= _children.ToArray();
        private bool _active;
        private bool _disposed;

        public UIComponentGroup(IController owner) =>
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));

        /// <summary>Transfers a fresh View to the component. Initializes once without opening a window.</summary>
        public UIComponentBinding AddOwned(IGeneratedUIBinding binding, AUIView view) => Add(binding, view, true);

        /// <summary>Shares an existing View. Only display subscriptions belong to this component.</summary>
        public UIComponentBinding AddBorrowed(IGeneratedUIBinding binding, AUIView view) => Add(binding, view, false);

        private UIComponentBinding Add(IGeneratedUIBinding binding, AUIView view, bool owned)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UIComponentGroup));
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            if (view == null) throw new ArgumentNullException(nameof(view));
            if (view.IsDestroyed) throw new ObjectDisposedException(view.GetType().FullName);
            if (binding is IUIWindow || Parents.TryGetValue(binding, out _))
                throw new InvalidOperationException("A window or attached binding cannot be added as a child.");
            var parent = this;
            while (true)
            {
                if (ReferenceEquals(parent._owner, binding))
                    throw new InvalidOperationException("Component hierarchy cannot contain cycles.");
                if (parent._owner is not IGeneratedUIBinding ancestor || !Parents.TryGetValue(ancestor, out parent))
                    break;
            }

            if (owned) view.ClaimComponentOwnership(_owner.GetArchitecture());

            var child = new UIComponentBinding(this, binding, view, owned);
            Parents.Add(binding, this);
            _children.Add(child);
            _snapshot = null;
            try
            {
                binding.Attach(view);
                if (owned) view.InitView(null);
                if (_active) child.Resume();
                return child;
            }
            catch
            {
                child.Dispose();
                throw;
            }
        }

        internal void Remove(UIComponentBinding child, IGeneratedUIBinding binding)
        {
            _children.Remove(child);
            _snapshot = null;
            Parents.Remove(binding);
        }

        public void Resume()
        {
            if (_disposed || _active) return;
            _active = true;
            try
            {
                // Display callbacks can add or remove siblings, or close the parent.
                foreach (var child in Snapshot)
                {
                    if (!_active) break;
                    child.Resume();
                }
            }
            catch
            {
                Suspend();
                throw;
            }
        }

        public void Suspend() => Stop(false);
        public void Dispose() => Stop(true);

        private void Stop(bool destroy)
        {
            if (_disposed || (!destroy && !_active)) return;
            _disposed = destroy;
            _active = false;
            List<Exception>? errors = null;
            var children = Snapshot;
            for (int i = children.Length - 1; i >= 0; i--)
            {
                try
                {
                    if (destroy) children[i].Dispose();
                    else children[i].Suspend();
                }
                catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            }
            if (errors != null) throw new AggregateException("Component cleanup failed.", errors);
        }
    }

    /// <summary>A single attachment. Dispose removes it from its parent, including while suspended.</summary>
    public sealed class UIComponentBinding : IDisposable
    {
        private readonly UIComponentGroup _parent;
        private readonly IGeneratedUIBinding _binding;
        private readonly AUIView _view;
        private readonly bool _owned;
        private bool _active;
        private bool _disposed;

        internal UIComponentBinding(UIComponentGroup parent, IGeneratedUIBinding binding, AUIView view, bool owned)
        {
            _parent = parent;
            _binding = binding;
            _view = view;
            _owned = owned;
        }

        public void Bind(IUIData data)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UIComponentBinding));
            _view.Bind(data);
        }

        internal void Resume()
        {
            if (_disposed || _active) return;
            _active = true;
            if (_owned) _view.OnViewEnabled();
            if (_active) _binding.RefreshBindings();
            if (_active && _binding is IUIComponent host) host.Components.Resume();
        }

        internal void Suspend()
        {
            if (!_active) return;
            _active = false;
            try { if (_binding is IUIComponent host) host.Components.Suspend(); }
            finally
            {
                try { _binding.SuspendBindings(); }
                finally { if (_owned) _view.OnViewDisabled(); }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                try { Suspend(); }
                finally { if (_binding is IUIComponent host) host.Components.Dispose(); }
            }
            finally
            {
                try { _binding.Detach(); }
                finally
                {
                    _parent.Remove(this, _binding);
                    if (_owned) _view.Dispose();
                }
            }
        }
    }
}
