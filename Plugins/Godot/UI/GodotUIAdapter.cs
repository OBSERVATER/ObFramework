using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using ObFramework.Adapter.Godot.ViewBinding;
using ObFramework.Plugins.UI;
using ObFramework.Plugins.UI.Controls;
using ObFramework.Core;
using ObFramework.Plugins.Resource;
using ObFramework.Plugins.Resource.Handle;

namespace ObFramework.Plugins.Godot.UI
{
    public sealed class GodotUIAdapter : IUIAdapter, IViewPresentation, IDisposable
    {
        private readonly IResourceService _assets;
        private readonly Dictionary<IUIWindow, (IHandle Handle, Node.ProcessModeEnum Mode)> _windows = new(ReferenceEqualityComparer.Instance);

        public UIRoot? Root { get; set; }
        public UIViewRegistry Registry { get; }

        public GodotUIAdapter(IResourceService assets, UIViewRegistry registry)
        {
            _assets = assets;
            Registry = registry;
        }

        private GodotViewBindings? _bindings;

        internal GodotUIAdapter Connect()
        {
            var bindings = GodotViewBindings.Current;
            if (bindings == null) return this;
            _bindings = bindings;
            bindings.Presentation = this;
            UIBindingDispatch.ConfigureMainThread(System.Environment.CurrentManagedThreadId,
                action => Callable.From(action).CallDeferred());
            return this;
        }

        public void Dispose()
        {
            if (_bindings == null) return;
            _bindings.Presentation = null;
            _bindings = null;
            UIBindingDispatch.ConfigureMainThread(-1, null);
        }

        bool IViewPresentation.ControlsBranch(Node node) => node is IUIWindow;

        void IViewPresentation.Attach(Node node, IController view)
        {
            if (node is IGeneratedUIBinding binding && view is AUIView uiView)
            {
                UIComponentGroup.AttachEngine(binding, uiView);
                binding.Attach(uiView);
                if (node is IUIComponent host) host.Components.SetContext(uiView);
            }
        }

        void IViewPresentation.Ready(Node node, IController view)
        {
            if (node is not IUIWindow && view is AUIView childView)
                childView.InitView(null);
        }

        void IViewPresentation.Refresh(Node node)
        {
            (node as IGeneratedUIBinding)?.RefreshBindings();
            if (node is IUIComponent host && node is not IUIWindow) host.Components.Resume();
        }

        void IViewPresentation.Suspend(Node node)
        {
            try { if (node is IUIComponent host && node is not IUIWindow) host.Components.Suspend(); }
            finally { (node as IGeneratedUIBinding)?.SuspendBindings(); }
        }

        void IViewPresentation.Detach(Node node)
        {
            // Failed automatic attachment must leave any parent-owned tree intact.
            var binding = node as IGeneratedUIBinding;
            if (binding != null && !UIComponentGroup.DetachEngine(binding)) return;
            try { if (node is IUIComponent host && node is not IUIWindow) host.Components.Dispose(); }
            finally { binding?.Detach(); }
        }

        public void Register<TView, TWindow>(string resourceKey)
            where TView : AUIView where TWindow : AUIWindow
            => Registry.Register<TView, TWindow>(resourceKey);

        public async Task<UIViewInstance?> CreateAsync(Type viewType, CancellationToken ct = default)
        {
            if (!Registry.TryGet(viewType, out var registration))
                throw new InvalidOperationException($"UI view '{viewType.FullName}' is not registered.");

            var views = GetBindings();
            IHandle? handle = null;
            Node? node = null;
            try
            {
                handle = await _assets.LoadAssetAsync<PackedScene>(registration.ResourceKey, ct);
                ct.ThrowIfCancellationRequested();
                var scene = handle.Get<PackedScene>()
                    ?? throw new InvalidOperationException($"Resource '{registration.ResourceKey}' is not a PackedScene.");
                node = scene.Instantiate();
                if (node is not Control control || node is not IUIWindow window ||
                    !registration.WindowType.IsInstanceOfType(window))
                    throw new InvalidOperationException($"Scene '{registration.ResourceKey}' has an invalid window root.");

                var mode = control.ProcessMode;
                control.Hide();
                control.ProcessMode = Node.ProcessModeEnum.Disabled;
                GetParent(window.Level).AddChild(control);
                views.CompleteBranchReady(control);
                ct.ThrowIfCancellationRequested();

                if (!TryGetView(window, out var view) || view.GetType() != registration.ViewType)
                    throw new InvalidOperationException($"Scene '{registration.ResourceKey}' did not bind '{viewType.FullName}'.");

                _windows.Add(window, (handle, mode));
                return new UIViewInstance(window, view);
            }
            catch
            {
                try
                {
                    if (GodotObject.IsInstanceValid(node)) node!.QueueFree();
                }
                finally { handle?.Dispose(); }
                throw;
            }
        }

        public void Open(UIViewInstance instance, IUIData? data = null)
        {
            if (!TryGetControl(instance.Window, out var control))
                throw new ObjectDisposedException(instance.Window.GetType().FullName);
            if (control.GetParent() != GetParent(instance.Window.Level))
                throw new InvalidOperationException("A bound UI window cannot change its parent.");

            var views = GetBindings();
            control.MoveToFront();
            control.ProcessMode = _windows[instance.Window].Mode;
            control.Show();
            views.ChangeBranchEnabled(control, true);
        }

        public void Close(UIViewInstance instance)
        {
            if (!TryGetControl(instance.Window, out var control)) return;
            control.Hide();
            control.ProcessMode = Node.ProcessModeEnum.Disabled;
            GodotViewBindings.Current?.ChangeBranchEnabled(control, false);
        }

        public void Release(UIViewInstance instance)
        {
            if (!_windows.Remove(instance.Window, out var state)) return;
            try
            {
                if (TryGetControl(instance.Window, out var control))
                {
                    try { Close(instance); }
                    finally { if (GodotObject.IsInstanceValid(control)) control.QueueFree(); }
                }
            }
            finally { state.Handle.Dispose(); }
        }

        public bool TryGetView(IUIWindow window, out AUIView view)
        {
            if (TryGetControl(window, out var control) && GodotViewBindings.Current is { } bindings &&
                bindings.TryGetView(control, out var bound) && bound is AUIView typed)
            {
                view = typed;
                return true;
            }
            view = null!;
            return false;
        }

        private static GodotViewBindings GetBindings() =>
            GodotViewBindings.Current is { IsReady: true } bindings ? bindings :
                throw new InvalidOperationException("Godot view binding runtime is not ready.");

        private Control GetParent(EUILevel level)
        {
            var root = Root ??= UIRoot.Ensure(Engine.GetMainLoop() as SceneTree
                ?? throw new InvalidOperationException("Godot UI requires a running scene tree."));
            return level switch
            {
                EUILevel.Scene => root.SceneRoot,
                EUILevel.Common => root.CommonRoot,
                EUILevel.Overlay => root.PopupRoot,
                _ => root.CommonRoot
            };
        }

        private static bool TryGetControl(IUIWindow window, out Control control)
        {
            if (window is Control candidate && GodotObject.IsInstanceValid(candidate) && !candidate.IsQueuedForDeletion())
            {
                control = candidate;
                return true;
            }
            control = null!;
            return false;
        }
    }
}
