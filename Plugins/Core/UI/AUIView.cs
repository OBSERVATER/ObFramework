using System;
using System.Collections.Generic;
using System.Threading;
using ObFramework.Core;

namespace ObFramework.Plugins.UI
{
    /// <summary>
    /// Engine-independent UI business View. It carries the managed business lifecycle
    /// (<see cref="OnInit"/>, <see cref="OnOpen"/>, <see cref="OnClose"/>, <see cref="OnDestroy"/>),
    /// the reusable child data entry point <see cref="Bind"/> and the notification channels used by
    /// generated engine bindings. Engine-specific rendering objects stay on the engine VC
    /// (<see cref="IUIWindow"/>); this type must never reference an engine type.
    /// </summary>
    public abstract class AUIView : IController, ICanSetArchitecture, IDisposable, IViewEnabled, IViewDisabled
    {
        private IArchitecture? _architecture;
        private IUIData? _data;
        internal event Action? Rebinding;
        internal bool IsRebinding { get; private set; }
        private bool _initialized;
        private bool _destroyed;

        internal bool IsDestroyed => _destroyed;
        private bool _ownershipClaimed;

        internal void ReserveOwnership() => _ownershipClaimed = true;

        internal void ClaimComponentOwnership(IArchitecture architecture)
        {
            if (_destroyed) throw new ObjectDisposedException(GetType().FullName);
            if (_ownershipClaimed)
                throw new InvalidOperationException("An initialized or owned View must be borrowed.");
            ((ICanSetArchitecture)this).SetArchitecture(architecture);
            // Reserve before invoking user Attach or OnInit callbacks, which can re-enter AddOwned.
            ReserveOwnership();
        }

        /// <summary>True after the managed <see cref="OnInit"/> ran once.</summary>
        public bool IsInitialized => _initialized;

        /// <summary>Data supplied by the latest managed open.</summary>
        public IUIData? Data => _data;

        /// <summary>Gets the Architecture this View belongs to. Assigned by the engine binding layer.</summary>
        public IArchitecture GetArchitecture()
        {
            return _architecture
                ?? throw new InvalidOperationException($"UI view '{GetType().FullName}' is not attached to an architecture.");
        }

        void ICanSetArchitecture.SetArchitecture(IArchitecture architecture)
        {
            var value = architecture ?? throw new ArgumentNullException(nameof(architecture));
            if (_architecture != null && !ReferenceEquals(_architecture, value))
                throw new InvalidOperationException($"UI view '{GetType().FullName}' already belongs to another architecture.");
            _architecture = value;
        }

        #region Lifecycle driven by UIManager

        internal void InitView(IUIData? data)
        {
            if (_initialized || _destroyed)
                return;
            // A window also owns its View while user initialization is in progress.
            ReserveOwnership();
            OnInit(data);
            _initialized = true;
        }

        internal void OpenView(IUIData? data)
        {
            if (_destroyed)
                return;
            _data = data;
            OnOpen(data);
        }

        internal void CloseView()
        {
            if (_destroyed)
                return;
            Exception? closeError = null;
            try { OnClose(); }
            catch (Exception error) { closeError = error; }
            try { CancelCommandsOnClose(); }
            catch (Exception error) when (closeError != null)
            {
                throw new AggregateException("UI view close failed.", closeError, error);
            }
            finally { _data = null; }
            if (closeError != null)
                throw closeError;
        }

        internal void DestroyView()
        {
            if (_destroyed)
                return;
            _destroyed = true;
            try { OnDestroy(); }
            finally
            {
                Rebinding = null;
                PropertyChanged = null;
                CommandStateChanged = null;
                var commands = Volatile.Read(ref _commands);
                if (commands != null)
                {
                    lock (commands)
                    {
                        commands.Running.Clear();
                        if (commands.Cancellations != null)
                        {
                            foreach (var entry in commands.Cancellations)
                                entry.Release();
                            commands.Cancellations.Clear();
                        }
                    }
                }
                _data = null;
            }
        }

        #endregion

        #region Reusable child data

        /// <summary>
        /// Reassigns data to an existing reusable child View. Does not re-run <see cref="OnInit"/>
        /// or the managed open/close lifecycle, and does not cancel running business tasks.
        /// </summary>
        public void Bind(IUIData data)
        {
            if (data == null)
                throw new ArgumentNullException(nameof(data));
            if (_destroyed)
                throw new ObjectDisposedException(GetType().FullName);
            // Retire old event delegates for every component borrowing this View.
            var listeners = Rebinding;
            if (listeners != null)
            {
                var previous = IsRebinding;
                IsRebinding = true;
                try { listeners(); }
                finally { IsRebinding = previous; }
                if (_destroyed) return;
            }
            OnBind(data);
        }

        protected virtual void OnInit(IUIData? data)
        {
        }

        protected virtual void OnOpen(IUIData? data)
        {
        }

        protected virtual void OnClose()
        {
        }

        protected virtual void OnBind(IUIData data)
        {
        }

        protected virtual void OnDestroy()
        {
        }

        public virtual void OnViewEnabled()
        {
        }

        public virtual void OnViewDisabled()
        {
        }

        #endregion

        #region Notifications

        /// <summary>
        /// Raised with the generated property name whenever observable state changes. Generated
        /// engine bindings subscribe once per display cycle and refresh the bound controls.
        /// </summary>
        public event Action<string>? PropertyChanged;

        /// <summary>
        /// Raised with the command name whenever its Running/CanExecute-visible state changes.
        /// </summary>
        public event Action<string>? CommandStateChanged;

        /// <summary>Raises <see cref="PropertyChanged"/> for a generated or View-authored property.</summary>
        protected void NotifyPropertyChanged(string propertyName)
        {
            if (string.IsNullOrEmpty(propertyName))
                return;
            PropertyChanged?.Invoke(propertyName);
        }

        /// <summary>
        /// Raises <see cref="CommandStateChanged"/> for a command whose CanExecute-visible state
        /// changed. Generated View code calls this for <c>[NotifyCanExecuteChangedFor]</c>
        /// dependencies so generated engine bindings refresh control interactability.
        /// </summary>
        protected void NotifyCommandStateChanged(string commandName)
        {
            if (string.IsNullOrEmpty(commandName))
                return;
            CommandStateChanged?.Invoke(commandName);
        }

        #endregion

        #region Command execution state

        // Command completions can resume on arbitrary threads (async continuations), while close
        // can request cancellation from the UI/main thread, so the per-View execution bookkeeping is
        // guarded. Business View state itself is not made thread-safe by the framework.
        private CommandState? _commands;

        private CommandState Commands =>
            LazyInitializer.EnsureInitialized(ref _commands, static () => new CommandState())!;

        /// <summary>True while at least one execution of the named command is running.</summary>
        public bool IsCommandRunning(string commandName)
        {
            var commands = Volatile.Read(ref _commands);
            if (commandName == null || commands == null)
                return false;
            lock (commands)
                return commands.Running.ContainsKey(commandName);
        }

        internal bool TryBeginCommandExecution(string commandName, bool allowConcurrent)
        {
            if (string.IsNullOrEmpty(commandName))
                throw new ArgumentException("Command name is required.", nameof(commandName));

            if (_destroyed)
                return false;

            var commands = Commands;
            lock (commands)
            {
                commands.Running.TryGetValue(commandName, out var count);
                if (!allowConcurrent && count != 0)
                    return false;

                commands.Running[commandName] = count + 1;
                if (count != 0)
                    return true;
            }

            try
            {
                NotifyCommandStateChanged(commandName);
            }
            catch
            {
                // A display subscriber threw while the command was starting. Restore the Running
                // state so the command is not blocked forever, then surface the binding error.
                EndCommandExecution(commandName);
                throw;
            }

            // A synchronous state subscriber may have destroyed the View.
            return !_destroyed;
        }

        internal void EndCommandExecution(string commandName)
        {
            if (Volatile.Read(ref _commands)?.End(commandName) != true)
                return;

            try
            {
                NotifyCommandStateChanged(commandName);
            }
            catch
            {
                // The command state is already consistent; a display subscriber throwing must not
                // replace the command's result or mask an exception raised by the business method.
            }
        }

        internal void RegisterCommandCancellation(string commandName, CancellationTokenSource source)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            var commands = Commands;
            lock (commands)
                (commands.Cancellations ??= new List<Cancellation>()).Add(new Cancellation(source));
        }

        internal void ReleaseCommandCancellation(CancellationTokenSource source)
        {
            if (source == null)
                return;
            var commands = Volatile.Read(ref _commands);
            if (commands == null)
                return;
            lock (commands)
            {
                var entries = commands.Cancellations;
                if (entries == null)
                    return;
                for (var i = 0; i < entries.Count; i++)
                {
                    if (entries[i].Source != source)
                        continue;
                    entries[i].Release();
                    entries.RemoveAt(i);
                    return;
                }
            }
        }

        private void CancelCommandsOnClose()
        {
            var commands = Volatile.Read(ref _commands);
            if (commands == null)
                return;

            List<Cancellation>? pending = null;
            lock (commands)
            {
                if (commands.Cancellations == null)
                    return;
                foreach (var entry in commands.Cancellations)
                {
                    if (entry.Requested)
                        continue;
                    entry.Requested = true;
                    (pending ??= new List<Cancellation>()).Add(entry);
                }
            }

            if (pending == null)
                return;
            foreach (var entry in pending)
            {
                lock (commands)
                {
                    if (entry.Released)
                        continue;
                    entry.Cancelling = true;
                }
                try { entry.Source.Cancel(); }
                catch (AggregateException)
                {
                    // A callback threw. Continue cancelling the other executions.
                }
                finally
                {
                    lock (commands)
                    {
                        entry.Cancelling = false;
                        if (entry.Released)
                            entry.Source.Dispose();
                    }
                }
            }
        }

        #endregion

        public void Dispose()
        {
            DestroyView();
        }

        private sealed class CommandState
        {
            public readonly Dictionary<string, int> Running = new Dictionary<string, int>(StringComparer.Ordinal);
            public List<Cancellation>? Cancellations;

            public bool End(string name)
            {
                lock (this)
                {
                    if (!Running.TryGetValue(name, out var count))
                        return false;
                    if (count == 1)
                        return Running.Remove(name);
                    Running[name] = count - 1;
                    return false;
                }
            }
        }

        // Cancel invokes user code outside the lock. A completion during that call
        // transfers disposal to the closing thread, since Dispose cannot race Cancel.
        private sealed class Cancellation
        {
            public readonly CancellationTokenSource Source;
            public bool Requested;
            public bool Cancelling;
            public bool Released;

            public Cancellation(CancellationTokenSource source) => Source = source;

            public void Release()
            {
                Released = true;
                if (!Cancelling)
                    Source.Dispose();
            }
        }
    }
}
