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
        private static readonly ConditionalWeakTable<IGeneratedUIBinding, AUIView> EngineViews = new();
        private readonly IController _owner;
        private readonly List<UIComponentBinding> _children = new();
        // Keep the current traversal stable if user callbacks mutate the group.
        private UIComponentBinding[]? _snapshot;
        private UIComponentBinding[] Snapshot => _snapshot ??= _children.ToArray();
        private bool _active;
        private bool _disposed;

        private bool _disconnected;
        internal bool CanDispatchEvents => _active && !_disconnected;
        internal AUIView? Context { get; private set; }

        internal static void AttachEngine(IGeneratedUIBinding binding, AUIView view)
        {
            if (Parents.TryGetValue(binding, out _))
                throw new InvalidOperationException("A parent already manages this component.");
            EngineViews.Add(binding, view);
            view.ReserveOwnership();
        }

        internal static bool DetachEngine(IGeneratedUIBinding binding) => EngineViews.Remove(binding);

        /// <summary>Changes the borrowed context used by inherited children and dynamic parameters.</summary>
        public void SetContext(AUIView? view) => SetContext(view, validated: false);

        internal void ValidateContext(AUIView view)
        {
            foreach (var child in Snapshot) child.ValidateContext(view);
        }

        internal void SetContext(AUIView? view, bool validated)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UIComponentGroup));
            if (view?.IsDestroyed == true) throw new ObjectDisposedException(view.GetType().FullName);
            if (!_disconnected && ReferenceEquals(Context, view)) return;
            if (!validated && view != null) ValidateContext(view);
            try
            {
                // A callback applying a new value can mutate the outgoing View. Disconnect
                // the whole dependent subtree before allowing any such callback to run.
                DisconnectContext();
                Context = view;
                _disconnected = false;
                foreach (var child in Snapshot)
                {
                    if (_disposed || !ReferenceEquals(Context, view)) break;
                    child.ChangeContext(view, validated: true);
                }
            }
            catch
            {
                Suspend();
                throw;
            }
        }

        internal void DisconnectContext()
        {
            if (!_active || _disconnected) return;
            _disconnected = true;
            foreach (var child in Snapshot) child.DisconnectContext();
        }

        /// <summary>
        /// Borrow this group's current View. Clear native targets when it becomes null.
        /// The callback runs with display and input subscriptions removed.
        /// </summary>
        public UIComponentBinding AddInherited<TView>(IGeneratedUIBinding binding, Action clearDisplay)
            where TView : AUIView
        {
            if (clearDisplay == null) throw new ArgumentNullException(nameof(clearDisplay));
            return Add(binding, Context, false, typeof(TView), clearDisplay);
        }

        public UIComponentGroup(IController owner) =>
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));

        /// <summary>Transfers a fresh View to the component. Initializes once without opening a window.</summary>
        public UIComponentBinding AddOwned(IGeneratedUIBinding binding, AUIView view) => Add(binding, view, true);

        /// <summary>Shares an existing View. Only display subscriptions belong to this component.</summary>
        public UIComponentBinding AddBorrowed(IGeneratedUIBinding binding, AUIView view) => Add(binding, view, false);

        private UIComponentBinding Add(IGeneratedUIBinding binding, AUIView? view, bool owned,
            Type? inherited = null, Action? clearDisplay = null)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UIComponentGroup));
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            if (view == null && inherited == null) throw new ArgumentNullException(nameof(view));
            if (view?.IsDestroyed == true) throw new ObjectDisposedException(view.GetType().FullName);
            if (binding is IUIWindow || EngineViews.TryGetValue(binding, out _) || Parents.TryGetValue(binding, out _))
                throw new InvalidOperationException("A window or attached binding cannot be added as a child.");
            var parent = this;
            while (true)
            {
                if (ReferenceEquals(parent._owner, binding))
                    throw new InvalidOperationException("Component hierarchy cannot contain cycles.");
                if (parent._owner is not IGeneratedUIBinding ancestor || !Parents.TryGetValue(ancestor, out parent))
                    break;
            }

            var child = new UIComponentBinding(this, binding, owned, inherited, clearDisplay);
            if (_owner is IUIComponentEventBinder binder)
                binder.BindComponentEvents(binding, child);
            child.ValidateChild(view);
            child.ValidateContext(Context);
            if (owned) view!.ClaimComponentOwnership(_owner.GetArchitecture());
            Parents.Add(binding, this);
            _children.Add(child);
            _snapshot = null;
            try
            {
                child.Attach(view, validated: inherited != null);
                if (owned) view!.InitView(null);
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
            if (destroy) Context = null;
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
    public sealed partial class UIComponentBinding : IDisposable
    {
        private readonly UIComponentGroup _parent;
        private readonly IGeneratedUIBinding _binding;
        private AUIView? _view;
        private readonly Type? _inherited;
        private readonly Action? _clearDisplay;
        private readonly bool _owned;
        private bool _enabled;
        private bool _active;
        private bool _disposed;

        internal UIComponentBinding(UIComponentGroup parent, IGeneratedUIBinding binding, bool owned, Type? inherited, Action? clearDisplay)
        {
            _parent = parent;
            _binding = binding;
            _inherited = inherited;
            _clearDisplay = clearDisplay;
            _owned = owned;
        }

        internal void Attach(AUIView? view, bool validated)
        {
            _view = view;
            try
            {
                if (view != null) _binding.Attach(view);
                if (!_disposed && ReferenceEquals(_view, view) && _binding is IUIComponent host)
                    host.Components.SetContext(view, validated);
            }
            catch
            {
                // A subsequent resume retries attachment after an interrupted context switch.
                if (_inherited != null) _view = null;
                throw;
            }
        }

        internal void ValidateContext(AUIView? view)
        {
            if (view == null || _disposed) return;
            if (_inherited != null && !_inherited.IsInstanceOfType(view))
                throw new ArgumentException($"Component {_binding.GetType().Name} expects {_inherited.Name}, got {view.GetType().Name}.");
            if (_parameters != null)
                foreach (var parameter in _parameters) parameter.Validate(view);
            if (_events != null)
                foreach (var componentEvent in _events)
                {
                    componentEvent.ValidateParent(view);
                    if (_inherited != null) componentEvent.ValidateChild(view);
                }
            // Independent components receive parent parameters but keep their own subtree context.
            if (_inherited != null && _binding is IUIComponent host)
                host.Components.ValidateContext(view);
        }

        internal void DisconnectContext()
        {
            if (!_active) return;
            try
            {
                if (_parameters != null)
                    foreach (var parameter in _parameters) parameter.Stop();
            }
            finally { StopEvents(); }
            if (_inherited == null) return;
            if (_view != null) _binding.SuspendBindings();
            if (_binding is IUIComponent host) host.Components.DisconnectContext();
        }

        internal void ChangeContext(AUIView? view, bool validated)
        {
            if (_disposed) return;
            if (_inherited != null && (_active || !ReferenceEquals(view, _view)))
            {
                if (_view != null)
                {
                    _view = null;
                    _binding.Detach();
                }
                if (_disposed || !ReferenceEquals(view, _parent.Context)) return;
                Attach(view, validated);
                if (!ReferenceEquals(view, _parent.Context)) return;
                if (_active) Refresh();
            }
            if (_active && _parameters != null && ReferenceEquals(view, _parent.Context)) ApplyParameters(true);
            if (_active && _events != null && ReferenceEquals(view, _parent.Context)) StartEvents();
        }

        private void Refresh()
        {
            if (_view == null) _clearDisplay!();
            else _binding.RefreshBindings();
        }

        public void Bind(IUIData data)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UIComponentBinding));
            if (_view == null) throw new InvalidOperationException("No inherited View is attached.");
            _view.Bind(data);
        }

        internal void Resume()
        {
            if (_disposed || _active) return;
            if (_inherited != null) ChangeContext(_parent.Context, validated: false);
            _active = true;
            if (_parameters != null) ApplyParameters();
            if (_active && _events != null) StartEvents();
            if (_active && _owned)
            {
                _enabled = true;
                _view!.OnViewEnabled();
            }
            if (_active) Refresh();
            if (_active && _binding is IUIComponent host) host.Components.Resume();
        }

        internal void Suspend()
        {
            if (!_active) return;
            _active = false;
            try
            {
                try
                {
                    if (_parameters != null)
                        foreach (var parameter in _parameters) parameter.Stop();
                }
                finally
                {
                    try { StopEvents(); }
                    finally { if (_binding is IUIComponent host) host.Components.Suspend(); }
                }
            }
            finally
            {
                try { _binding.SuspendBindings(); }
                finally
                {
                    if (_enabled)
                    {
                        _enabled = false;
                        _view!.OnViewDisabled();
                    }
                }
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
                    if (_owned) _view!.Dispose();
                }
            }
        }
    }
}
