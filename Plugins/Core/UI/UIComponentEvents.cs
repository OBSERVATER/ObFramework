using System;
using System.Collections.Generic;
using System.Threading;

namespace ObFramework.Plugins.UI
{
    /// <summary>
    /// Implemented by generated parent controllers that declare <c>[UIBindComponentEvent]</c>
    /// attributes so <see cref="UIComponentGroup"/> attaches validated child-to-parent event
    /// forwarding for each matching child component.
    /// </summary>
    public interface IUIComponentEventBinder
    {
        void BindComponentEvents(Controls.IGeneratedUIBinding child, UIComponentBinding binding);
    }

    public sealed partial class UIComponentBinding
    {
        private List<IComponentEvent>? _events;
        private int _eventEpoch;

        /// <summary>
        /// Subscribes to a parameterless event on the child component's View while this attachment
        /// is active and the parent group has a matching View context.
        /// </summary>
        public UIComponentBinding OnViewEvent<TChild, TParent>(
            Func<TChild, Action, Action> subscribe,
            Action<TParent> handler)
            where TChild : AUIView
            where TParent : AUIView =>
            AddEvent(new ViewEvent<TChild, TParent>(
                this, subscribe ?? throw new ArgumentNullException(nameof(subscribe)),
                handler ?? throw new ArgumentNullException(nameof(handler))));

        /// <summary>
        /// Subscribes to a typed single-parameter event on the child component's View while this
        /// attachment is active and the parent group has a matching View context.
        /// </summary>
        public UIComponentBinding OnViewEvent<TChild, TParent, TArg>(
            Func<TChild, Action<TArg>, Action> subscribe,
            Action<TParent, TArg> handler)
            where TChild : AUIView
            where TParent : AUIView =>
            AddEvent(new ViewEvent<TChild, TParent, TArg>(
                this, subscribe ?? throw new ArgumentNullException(nameof(subscribe)),
                handler ?? throw new ArgumentNullException(nameof(handler))));

        private UIComponentBinding AddEvent(IComponentEvent componentEvent)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UIComponentBinding));
            if (_view != null) componentEvent.ValidateChild(_view);
            if (_parent.Context != null) componentEvent.ValidateParent(_parent.Context);
            (_events ??= new List<IComponentEvent>()).Add(componentEvent);
            try
            {
                if (_active)
                {
                    if (_events.Count == 1) StartEvents();
                    else componentEvent.Start(_view, _parent.Context);
                }
                return this;
            }
            catch
            {
                _events.Remove(componentEvent);
                componentEvent.Invalidate()?.Invoke();
                throw;
            }
        }

        internal void ValidateChild(AUIView? view)
        {
            if (view == null || _events == null) return;
            foreach (var componentEvent in _events) componentEvent.ValidateChild(view);
        }

        private void StartEvents()
        {
            var events = _events;
            if (events == null || events.Count == 0) return;
            var context = _parent.Context;
            var view = _view;
            if (view == null || context == null) return;
            view.Rebinding += RefreshEvents;
            if (!ReferenceEquals(context, view)) context.Rebinding += RefreshEvents;
            RefreshEvents();
        }

        private void RefreshEvents()
        {
            if (!_active || _disposed || !_parent.CanDispatchEvents) return;
            var events = _events!;
            var view = _view;
            var context = _parent.Context;
            int epoch = ++_eventEpoch;
            // A callback can add events, suspend/resume the parent, switch contexts, or dispose the child.
            int count = events.Count;
            try
            {
                for (int i = 0; i < count && _eventEpoch == epoch && _active &&
                    ReferenceEquals(context, _parent.Context) && ReferenceEquals(view, _view); i++)
                {
                    events[i].Start(view, context);
                }
            }
            catch
            {
                if (_eventEpoch == epoch)
                    StopEvents();
                throw;
            }
        }

        private void StopEvents()
        {
            _eventEpoch++;
            var events = _events;
            if (events == null || events.Count == 0) return;
            if (_view != null) _view.Rebinding -= RefreshEvents;
            var parent = _parent.Context;
            if (parent != null && !ReferenceEquals(parent, _view)) parent.Rebinding -= RefreshEvents;
            if (events.Count == 1)
            {
                events[0].Invalidate()?.Invoke();
                return;
            }

            List<Exception>? errors = null;
            // Invalidate every callback before any custom remove accessor can raise another event.
            var snapshot = new Action?[events.Count];
            for (int i = 0; i < snapshot.Length; i++)
                snapshot[i] = events[i].Invalidate();
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                try { snapshot[i]?.Invoke(); }
                catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            }
            if (errors != null)
                throw errors.Count == 1 ? errors[0] : new AggregateException("Component event cleanup failed.", errors);
        }

        private interface IComponentEvent
        {
            void ValidateChild(AUIView child);
            void ValidateParent(AUIView parent);
            void Start(AUIView? child, AUIView? parent);
            Action? Invalidate();
        }

        private abstract class ViewEventBase<TChild, TParent> : IComponentEvent
            where TChild : AUIView
            where TParent : AUIView
        {
            private readonly UIComponentBinding _binding;
            protected ViewEventBase(UIComponentBinding binding) => _binding = binding;

            private Action? _unsubscribe;
            private int _cycle;

            public void ValidateChild(AUIView child)
            {
                if (child is not TChild)
                    throw new ArgumentException($"Component event expects child View {typeof(TChild).Name}, got {child.GetType().Name}.");
            }

            public void ValidateParent(AUIView parent)
            {
                if (parent is not TParent)
                    throw new ArgumentException($"Component event expects parent View {typeof(TParent).Name}, got {parent.GetType().Name}.");
            }

            public void Start(AUIView? child, AUIView? parent)
            {
                var remove = Invalidate();
                int cycle = Volatile.Read(ref _cycle);
                remove?.Invoke();
                if (child == null || parent == null || Volatile.Read(ref _cycle) != cycle) return;
                ValidateChild(child);
                ValidateParent(parent);
                var unsubscribe = Subscribe((TChild)child, (TParent)parent, cycle);
                // Reentrant or concurrent Stop/Suspend/Dispose invalidates this cycle immediately.
                if (Volatile.Read(ref _cycle) != cycle ||
                    Interlocked.CompareExchange(ref _unsubscribe, unsubscribe, null) != null)
                {
                    unsubscribe();
                    return;
                }
                if (Volatile.Read(ref _cycle) != cycle &&
                    ReferenceEquals(Interlocked.CompareExchange(ref _unsubscribe, null, unsubscribe), unsubscribe))
                {
                    unsubscribe();
                }
            }

            protected bool IsCurrent(int cycle, TChild child, TParent parent) => Volatile.Read(ref _cycle) == cycle &&
                !child.IsDestroyed && !parent.IsDestroyed && !child.IsRebinding && !parent.IsRebinding &&
                _binding._active && !_binding._disposed && _binding._parent.CanDispatchEvents;

            // Keep closure allocation off the main-thread path. Both borrowed Views can be
            // rebound independently while the callback waits in the main-thread queue.
            protected void Post<TState>(int cycle, TChild child, TParent parent, TState state, Action<TParent, TState> invoke)
            {
                UIBindingDispatch.Post(() =>
                {
                    if (UIBindingDispatch.IsMainThread && IsCurrent(cycle, child, parent))
                        invoke(parent, state);
                });
            }

            protected abstract Action Subscribe(TChild child, TParent parent, int cycle);

            public Action? Invalidate()
            {
                Interlocked.Increment(ref _cycle);
                return Interlocked.Exchange(ref _unsubscribe, null);
            }
        }

        private sealed class ViewEvent<TChild, TParent> : ViewEventBase<TChild, TParent>
            where TChild : AUIView
            where TParent : AUIView
        {
            private readonly Func<TChild, Action, Action> _subscribe;
            private readonly Action<TParent> _handler;

            public ViewEvent(UIComponentBinding binding, Func<TChild, Action, Action> subscribe, Action<TParent> handler) : base(binding)
            {
                _subscribe = subscribe;
                _handler = handler;
            }

            protected override Action Subscribe(TChild child, TParent parent, int cycle)
            {
                void Emit()
                {
                    if (!IsCurrent(cycle, child, parent)) return;
                    if (UIBindingDispatch.IsMainThread) _handler(parent);
                    else Post(cycle, child, parent, _handler, static (view, handler) => handler(view));
                }

                return _subscribe(child, Emit)
                    ?? throw new InvalidOperationException($"Event subscriber for {typeof(TChild).Name} returned null.");
            }
        }

        private sealed class ViewEvent<TChild, TParent, TArg> : ViewEventBase<TChild, TParent>
            where TChild : AUIView
            where TParent : AUIView
        {
            private readonly Func<TChild, Action<TArg>, Action> _subscribe;
            private readonly Action<TParent, TArg> _handler;

            public ViewEvent(UIComponentBinding binding, Func<TChild, Action<TArg>, Action> subscribe, Action<TParent, TArg> handler) : base(binding)
            {
                _subscribe = subscribe;
                _handler = handler;
            }

            protected override Action Subscribe(TChild child, TParent parent, int cycle)
            {
                void Emit(TArg arg)
                {
                    if (!IsCurrent(cycle, child, parent)) return;
                    if (UIBindingDispatch.IsMainThread) _handler(parent, arg);
                    else Post(cycle, child, parent, arg, _handler);
                }

                return _subscribe(child, Emit)
                    ?? throw new InvalidOperationException($"Event subscriber for {typeof(TChild).Name} returned null.");
            }
        }
    }
}
