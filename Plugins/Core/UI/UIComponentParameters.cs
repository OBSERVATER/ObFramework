using System;
using System.Collections.Generic;
using ObFramework.Core;

namespace ObFramework.Plugins.UI
{
    public sealed partial class UIComponentBinding
    {
        private List<IParameter>? _parameters;

        /// <summary>Applies a fixed input each time this component starts displaying.</summary>
        public UIComponentBinding Constant<T>(T value, Action<T> apply) =>
            AddParameter(new ConstantParameter<T>(value, apply));

        /// <summary>Follows a bindable property on the parent View. A null context supplies default(T).</summary>
        public UIComponentBinding From<TParent, T>(Func<TParent, IReadonlyBindableProperty<T>> source, Action<T> apply)
            where TParent : AUIView =>
            AddParameter(new Parameter<TParent, T>(null, source ?? throw new ArgumentNullException(nameof(source)), apply));

        /// <summary>Re-evaluates a pure selector on parent property notifications, forwarding changed values only.</summary>
        public UIComponentBinding Observe<TParent, T>(Func<TParent, T> source, Action<T> apply)
            where TParent : AUIView =>
            AddParameter(new Parameter<TParent, T>(source ?? throw new ArgumentNullException(nameof(source)), null, apply));

        private UIComponentBinding AddParameter(IParameter parameter)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UIComponentBinding));
            if (_parent.Context != null) parameter.Validate(_parent.Context);
            (_parameters ??= new List<IParameter>()).Add(parameter);
            try
            {
                if (_active) parameter.Start(_parent.Context);
                return this;
            }
            catch
            {
                _parameters.Remove(parameter);
                parameter.Stop();
                throw;
            }
        }

        private void ApplyParameters(bool contextChanged = false)
        {
            var context = _parent.Context;
            // An input callback can add another parameter, suspend the parent or replace its context.
            int count = _parameters!.Count;
            for (int i = 0; i < count && _active && ReferenceEquals(context, _parent.Context); i++)
            {
                var parameter = _parameters[i];
                if (!contextChanged || !parameter.Fixed) parameter.Start(context);
            }
        }

        private interface IParameter
        {
            bool Fixed { get; }
            void Validate(AUIView context);
            void Start(AUIView? context);
            void Stop();
        }

        private sealed class ConstantParameter<T> : IParameter
        {
            private readonly T _value;
            private readonly Action<T> _apply;
            public bool Fixed => true;

            public ConstantParameter(T value, Action<T> apply)
            {
                _value = value;
                _apply = apply ?? throw new ArgumentNullException(nameof(apply));
            }

            public void Validate(AUIView context) { }
            public void Start(AUIView? context) => _apply(_value);
            public void Stop() { }
        }

        private sealed class Parameter<TParent, T> : IParameter where TParent : AUIView
        {
            private readonly Func<TParent, T>? _read;
            private readonly Func<TParent, IReadonlyBindableProperty<T>>? _source;
            private readonly Action<T> _apply;
            private Action? _unsubscribe;
            private int _cycle;
            public bool Fixed => false;

            public Parameter(Func<TParent, T>? read, Func<TParent, IReadonlyBindableProperty<T>>? source,
                Action<T> apply)
            {
                _read = read;
                _source = source;
                _apply = apply ?? throw new ArgumentNullException(nameof(apply));
            }

            public void Validate(AUIView context)
            {
                if (context is not TParent)
                    throw new ArgumentException($"Parameter expects {typeof(TParent).Name}, got {context.GetType().Name}.");
            }

            public void Start(AUIView? context)
            {
                Stop();
                if (context == null)
                {
                    _apply(default!);
                    return;
                }

                var parent = (TParent)context;
                var source = _source?.Invoke(parent);
                if (_source != null && source == null)
                    throw new InvalidOperationException($"Missing {typeof(T).Name} parameter source on {typeof(TParent).Name}.");

                int cycle = _cycle;
                T previous = default!;
                bool initial = true;
                void Update()
                {
                    // A publisher can still invoke a copied delegate after unsubscription.
                    if (_cycle != cycle) return;
                    T value = source != null ? source.Value : _read!(parent);
                    if (!initial && EqualityComparer<T>.Default.Equals(value, previous)) return;
                    previous = value;
                    initial = false;
                    _apply(value);
                }
                Action update = Update;

                if (source != null)
                {
                    void OnValue(T _) => UIBindingDispatch.Post(update);
                    _unsubscribe = () => source.UnBind(OnValue);
                    source.Bind(OnValue);
                }
                else
                {
                    void OnProperty(string _) => UIBindingDispatch.Post(update);
                    _unsubscribe = () => parent.PropertyChanged -= OnProperty;
                    parent.PropertyChanged += OnProperty;
                }
                Update();
            }

            public void Stop()
            {
                _cycle++;
                var unsubscribe = _unsubscribe;
                _unsubscribe = null;
                unsubscribe?.Invoke();
            }
        }
    }
}
