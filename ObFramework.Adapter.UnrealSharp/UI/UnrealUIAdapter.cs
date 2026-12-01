using ObFramework.Integrated.UI.Controls;
using ObFramework.Adapter.UnrealSharp.Diagnostics;
using ObFramework.Core;
using ObFramework.Extension.Integrated;
using ObFramework.Integrated.Clock;
using ObFramework.Integrated.UI;
using ObFramework.Integrated.ViewBinding;
using UnrealSharp;
using UnrealSharp.CoreUObject;
using UnrealSharp.Engine;
using UnrealSharp.UMG;

namespace ObFramework.Adapter.UnrealSharp.UI;

/// <summary>
/// UnrealSharp implementation of the final <see cref="IUIAdapter"/> pair contract.
/// <para>
/// A window is a UMG widget class loaded asynchronously through the Unreal context
/// (<c>UObject.AsyncStaticLoadClass</c>) from its registration resource key, conventionally
/// <c>/Game/UI/{ViewName}.{ViewName}_C</c>. It is created with <c>UObject.CreateWidget</c> on the
/// owning <see cref="APlayerController"/>, kept alive with a <see cref="TStrongObjectPtr{T}"/> and
/// added to the Scene/Common/Overlay canvas hierarchy provided by <see cref="UIRoot"/>. Each widget
/// is paired with one business <see cref="AUIView"/> created by its generated binding or registration factory.
/// UIManager drives the business lifecycle; this adapter only creates, adds, hides and destroys
/// native widgets.
/// </para>
/// <para>
/// Architecture resolution: the factory receives <see cref="UIViewRegistration.Factory"/>'s
/// <see cref="IArchitecture"/>. It is either the architecture supplied to the constructor (or
/// <see cref="Architecture"/>) or, when none was supplied, the architecture reported by the created
/// engine widget through <see cref="IUIWindow.GetArchitecture"/>. No engine type leaks into the
/// Framework and no assembly scanning or setup.json read happens here.
/// </para>
/// <para>
/// The adapter owns the generated control binding and the paired View. It attaches the architecture to the View
/// (<see cref="ICanSetArchitecture.SetArchitecture"/>) and disposes the View exactly once in
/// <see cref="Release"/>; <see cref="UIManager"/> must not dispose it independently.
/// </para>
/// <para>
/// Call <see cref="InitAsync"/> once before opening UI (for example from the
/// <see cref="UIPlugin"/> initialization callback) and <see cref="Deinit"/> on shutdown.
/// </para>
/// </summary>
public class UnrealUIAdapter : IUIAdapter
{
    private const string RootClassPath = "/Game/UI/WBP_ObUIRoot.WBP_ObUIRoot_C";

    private readonly Dictionary<IUIWindow, WindowState> _windows = new(ReferenceEqualityComparer.Instance);
    private APlayerController? _initialController;
    private ULocalPlayer? _owningPlayer;
    private UObFrameworkLocalPlayerSubsystem? _playerSubsystem;
    private TStrongObjectPtr<UObject>? _rootHandle;
    private int _lifetime;

    /// <summary>UIRoot that provides the Scene/Common/Popup canvases. Available after <see cref="InitAsync"/>.</summary>
    public UIRoot? Root { get; private set; }

    /// <summary>
    /// Architecture passed to registration factories. When null (default) the architecture is read
    /// from the created engine widget's <see cref="IUIWindow.GetArchitecture"/>.
    /// </summary>
    public IArchitecture? Architecture { get; set; }

    /// <summary>
    /// Adapter-owned explicit registration map. Hand-written startup code and future generated
    /// <c>RegisterAll</c> code register through <see cref="Register{TView,TWindow}"/> or directly
    /// through this registry. Registration is never inferred by scanning assemblies.
    /// </summary>
    public UIViewRegistry Registry { get; } = new();

    /// <param name="owningController">Initial controller of the local player whose screen hosts the widgets.</param>
    /// <param name="architecture">
    /// Optional architecture forwarded to View factories. When omitted it is resolved from the created
    /// widget, which keeps the existing PlayerController-only adapter construction working
    /// (PluginApplication creates the architecture after plugin init).
    /// </param>
    public UnrealUIAdapter(APlayerController owningController, IArchitecture? architecture = null)
    {
        _initialController = owningController ?? throw new ArgumentNullException(nameof(owningController));
        Architecture = architecture;
    }

    #region Registration

    /// <summary>Registers a Widget Blueprint whose managed window declares a generated View binding.</summary>
    public void Register<TView, TWindow>(string resourceKey)
        where TView : AUIView
        where TWindow : class, IUIWindow
        => Registry.Register<TView, TWindow>(resourceKey);

    /// <summary>
    /// Hand-written registration of one business View. The factory is an explicit delegate, never
    /// reflection, and receives the resolved architecture. Example:
    /// <code>
    /// ui.Register&lt;ShopView, ShopWindow&gt;("/Game/UI/ShopView.ShopView_C", architecture => new ShopView(architecture));
    /// </code>
    /// Duplicate View types are rejected by <see cref="UIViewRegistry"/>.
    /// </summary>
    public void Register<TView, TWindow>(string resourceKey, Func<IArchitecture, TView> factory)
        where TView : AUIView
        where TWindow : class, IUIWindow
    {
        if (factory == null)
            throw new ArgumentNullException(nameof(factory));
        Registry.Register<TView, TWindow>(resourceKey, factory);
    }

    /// <summary>
    /// Non-generic registration overload matching <see cref="UIViewRegistry.Register(Type, Type, string, Func{IArchitecture, AUIView})"/>.
    /// </summary>
    public void Register(Type viewType, Type windowType, string resourceKey, Func<IArchitecture, AUIView> factory)
    {
        if (factory == null)
            throw new ArgumentNullException(nameof(factory));
        Registry.Register(viewType, windowType, resourceKey, factory);
    }

    #endregion

    #region Lifecycle

    /// <summary>Creates the engine UIRoot widget, adds it to the owning player screen and caches its handle.</summary>
    public async Task InitAsync(CancellationToken ct = default)
    {
        if (Root != null)
            return;

        ct.ThrowIfCancellationRequested();

        var lifetime = _lifetime;
        ConfigureBindingDispatch();
        var player = GetOwningPlayer();
        _ = GetPlayerController(player);

        var widgetClass = await UObject.AsyncStaticLoadClass<UUserWidget>(RootClassPath)
            .ConfigureWithUnrealContext();

        ct.ThrowIfCancellationRequested();

        EnsureLifetime(lifetime);
        if (Root != null)
            return;

        var controller = GetPlayerController(player);
        var playerSubsystem = UObject.GetLocalPlayerSubsystem<UObFrameworkLocalPlayerSubsystem>(controller);
        if (playerSubsystem is not { IsDestroyed: false })
            throw new InvalidOperationException("The local player has no ObFramework UI subsystem.");

        var widget = UObject.CreateWidget(widgetClass, controller);

        if (widget == null || widget.IsDestroyed)
            throw new InvalidOperationException($"Failed to create UIRoot: {RootClassPath}");

        var handle = new TStrongObjectPtr<UObject>(widget);

        try
        {
            var root = new UIRoot(widget);

            ct.ThrowIfCancellationRequested();

            AttachRoot(widget, player);
            EnsureLifetime(lifetime);
            ct.ThrowIfCancellationRequested();

            playerSubsystem.ControllerChanged += OnControllerChanged;
            _playerSubsystem = playerSubsystem;
            Root = root;
            _rootHandle = handle;
        }
        catch
        {
            try
            {
                if (!widget.IsDestroyed)
                    widget.RemoveFromParent();
            }
            finally
            {
                handle.Dispose();
            }

            throw;
        }
    }

    /// <summary>Releases every live pair and then the engine UIRoot widget.</summary>
    public void Deinit()
    {
        _lifetime++;
        if (_playerSubsystem is { } playerSubsystem)
        {
            playerSubsystem.ControllerChanged -= OnControllerChanged;
            _playerSubsystem = null;
        }

        var root = Root;
        var rootHandle = _rootHandle;
        Root = null;
        _rootHandle = null;

        var errors = new List<Exception>();

        foreach (var window in new List<IUIWindow>(_windows.Keys))
        {
            if (!_windows.TryGetValue(window, out var state))
                continue;

            try
            {
                Release(new UIViewInstance(window, state.View));
            }
            catch (Exception error)
            {
                errors.Add(error);
            }
        }

        try
        {
            if (root is { Widget.IsDestroyed: false })
                root.Widget.RemoveFromParent();
        }
        catch (Exception error)
        {
            errors.Add(error);
        }
        try
        {
            rootHandle?.Dispose();
        }
        catch (Exception error)
        {
            errors.Add(error);
        }

        if (errors.Count > 0)
            throw new AggregateException("Unreal UI adapter shutdown failed.", errors);
    }

    #endregion

    #region IUIAdapter

    /// <summary>
    /// Loads the registered widget class asynchronously, creates the widget on the owning controller,
    /// creates the paired business View through the registration factory and returns the inactive pair.
    /// No business lifecycle method is invoked.
    /// </summary>
    public async Task<UIViewInstance?> CreateAsync(Type viewType, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(viewType);

        if (!Registry.TryGet(viewType, out var registration))
        {
            throw new InvalidOperationException(
                $"UI view '{viewType.FullName}' is not registered. Call {nameof(Register)} during application startup.");
        }

        if (!typeof(UUserWidget).IsAssignableFrom(registration.WindowType) ||
            !typeof(IUIWindow).IsAssignableFrom(registration.WindowType))
        {
            throw new ArgumentException(
                $"Registered window type '{registration.WindowType.FullName}' must inherit UUserWidget and implement IUIWindow.");
        }

        var location = registration.ResourceKey;

        ct.ThrowIfCancellationRequested();
        var lifetime = _lifetime;
        _ = GetRoot();

        var widgetClass = await UObject.AsyncStaticLoadClass<UUserWidget>(location)
            .ConfigureWithUnrealContext();

        ct.ThrowIfCancellationRequested();

        EnsureLifetime(lifetime);
        var root = GetRoot();
        var controller = GetPlayerController(GetOwningPlayer());

        var widget = UObject.CreateWidget(widgetClass, controller);

        if (widget == null || widget.IsDestroyed)
            throw new InvalidOperationException($"Failed to create widget: {location}");

        if (widget is not IUIWindow window || !registration.WindowType.IsInstanceOfType(widget))
        {
            widget.RemoveFromParent();

            throw new InvalidOperationException(
                $"Widget {location} is not compatible with {registration.WindowType.FullName}");
        }

        // Create hidden: CreateAsync only prepares the pair, UIManager decides when to show it.
        var handle = new TStrongObjectPtr<UObject>(widget);
        AUIView? view = null;

        try
        {
            widget.Visibility = ESlateVisibility.Collapsed;
            // Add to the UIRoot canvas while hidden so the widget is initialized before the View
            // factory asks it for its architecture.
            GetParent(root, window.Level).AddChildToCanvas(widget);

            view = CreateView(registration, window);
            (window as IGeneratedUIBinding)?.Attach(view);
            EnsureLifetime(lifetime);
            ct.ThrowIfCancellationRequested();
            _windows.Add(window, new WindowState(view, handle));

            return new UIViewInstance(window, view);
        }
        catch
        {
            try
            {
                try { (window as IGeneratedUIBinding)?.Detach(); }
                finally { view?.Dispose(); }
            }
            finally
            {
                try
                {
                    if (!widget.IsDestroyed)
                        widget.RemoveFromParent();
                }
                finally
                {
                    handle.Dispose();
                }
            }

            throw;
        }
    }

    /// <summary>
    /// Adds the existing native widget to its <see cref="EUILevel"/> canvas when needed and makes it
    /// visible. No business lifecycle call.
    /// </summary>
    public void Open(UIViewInstance instance, IUIData? data = null)
    {
        if (instance.Window is not UUserWidget widget)
            throw new ArgumentException("Unreal UI window must be a UUserWidget.", nameof(instance));

        if (widget.IsDestroyed)
            throw new ObjectDisposedException(widget.GetType().FullName, "Cannot open a destroyed Unreal UI widget.");

        var parent = GetParent(GetRoot(), instance.Level);
        if (!parent.HasChild(widget))
        {
            if (widget.Parent != null)
                widget.RemoveFromParent();

            parent.AddChildToCanvas(widget);
        }

        widget.Visibility = ESlateVisibility.Visible;
        var state = _windows[instance.Window];
        state.Enable();
        if (state.Enabled) (instance.Window as IGeneratedUIBinding)?.RefreshBindings();
    }

    /// <summary>Collapses the native widget. No business lifecycle call.</summary>
    public void Close(UIViewInstance instance)
    {
        try
        {
            (instance.Window as IGeneratedUIBinding)?.SuspendBindings();
            if (_windows.TryGetValue(instance.Window, out var state)) state.Disable();
        }
        finally
        {
            if (instance.Window is UUserWidget { IsDestroyed: false } widget)
                widget.Visibility = ESlateVisibility.Collapsed;
        }
    }

    /// <summary>
    /// Removes the native widget from its parent and disposes the strong object handle, then disposes
    /// the paired business View exactly once. The adapter releases generated control subscriptions
    /// before disposing the native and managed objects.
    /// </summary>
    public void Release(UIViewInstance instance)
    {
        if (instance.Window == null || !_windows.Remove(instance.Window, out var state))
            return;

        try
        {
            try
            {
                try { (instance.Window as IGeneratedUIBinding)?.Detach(); }
                finally { state.Disable(); }
            }
            finally
            {
                if (instance.Window is UUserWidget { IsDestroyed: false } widget)
                    widget.RemoveFromParent();
            }
        }
        finally
        {
            try
            {
                state.Handle.Dispose();
            }
            finally
            {
                state.View.Dispose();
            }
        }
    }

    /// <summary>True while the widget still owns a live VC/View pair (not yet released).</summary>
    public bool TryGetView(IUIWindow window, out AUIView view)
    {
        if (window != null && _windows.TryGetValue(window, out var state))
        {
            view = state.View;
            return true;
        }

        view = null!;
        return false;
    }

    #endregion

    private AUIView CreateView(UIViewRegistration registration, IUIWindow window)
    {
        var architecture = Architecture ?? window.GetArchitecture()
            ?? throw new InvalidOperationException(
                $"Unreal UI window '{window.GetType().FullName}' returned no architecture for view '{registration.ViewType.FullName}'.");

        var view = registration.Factory is { } factory
            ? factory(architecture) ?? throw new InvalidOperationException(
                $"The registration factory for '{registration.ViewType.FullName}' returned null.")
            : window is IGeneratedViewBinding<AUIView> source && source.ControllerType == registration.WindowType
                ? source.CreateView(architecture)
                : throw new InvalidOperationException(
                    $"Window '{registration.WindowType.FullName}' needs [BindView] or an explicit registration factory for '{registration.ViewType.FullName}'.");

        try
        {
            if (!registration.ViewType.IsInstanceOfType(view))
            {
                throw new InvalidOperationException(
                    $"The registration factory for '{registration.ViewType.FullName}' returned '{view.GetType().FullName}'.");
            }

            ((ICanSetArchitecture)view).SetArchitecture(architecture);
            return view;
        }
        catch
        {
            view.Dispose();
            throw;
        }
    }

    private ULocalPlayer GetOwningPlayer()
    {
        if (_owningPlayer is null && _initialController is { IsDestroyed: false } controller)
        {
            _owningPlayer = controller.LocalPlayer;
            if (_owningPlayer != null)
                _initialController = null;
        }

        return _owningPlayer is { IsDestroyed: false } player
            ? player
            : throw new InvalidOperationException("Unreal UI requires a live local player.");
    }

    private static APlayerController GetPlayerController(ULocalPlayer player) =>
        player.PlayerController is { IsDestroyed: false } controller
            ? controller
            : throw new InvalidOperationException("The local player has no active PlayerController.");

    private UIRoot GetRoot() => Root is { Widget.IsDestroyed: false } root
        ? root
        : throw new InvalidOperationException("UnrealUIAdapter has no live UIRoot. Call InitAsync first.");

    private void EnsureLifetime(int lifetime)
    {
        if (lifetime != _lifetime)
            throw new OperationCanceledException("Unreal UI shut down while loading a widget class.");
    }

    private static void AttachRoot(UUserWidget widget, ULocalPlayer player)
    {
        var viewport = UObject.GetEngineSubsystem<UGameViewportSubsystem>();
        if (viewport is not { IsDestroyed: false })
            throw new InvalidOperationException("Unreal UI requires a game viewport.");

        if (viewport.IsWidgetAdded(widget))
            return;

        var slot = viewport.GetWidgetSlot(widget);
        slot.AutoRemoveOnWorldRemoved = false;
        if (!viewport.AddWidgetForPlayer(widget, player, slot))
            throw new InvalidOperationException("Failed to add UIRoot to the local player's screen.");
    }

    private static void ConfigureBindingDispatch()
    {
        var context = new UnrealSynchronizationContext(NamedThread.GameThread);
        UIBindingDispatch.ConfigureMainThread(Environment.CurrentManagedThreadId, action => context.Post(_ => action(), null));
    }

    private void OnControllerChanged(APlayerController controller)
    {
        ConfigureBindingDispatch();
        if (controller is not { IsDestroyed: false } || Root is not { Widget.IsDestroyed: false } root ||
            _owningPlayer is not { IsDestroyed: false } player || !ReferenceEquals(player.PlayerController, controller))
            return;

        try
        {
            // UMG updates constructed widgets' player context before notifying local-player subsystems.
            AttachRoot(root.Widget, player);
        }
        catch (Exception error)
        {
            ObFLog.LogError(error.ToString());
        }
    }

    private static UCanvasPanel GetParent(UIRoot root, EUILevel level)
    {
        return level switch
        {
            EUILevel.Scene => root.SceneRoot,
            EUILevel.Common => root.CommonRoot,
            EUILevel.Overlay => root.PopupRoot,
            _ => root.CommonRoot
        };
    }

    private sealed class WindowState
    {
        public WindowState(AUIView view, TStrongObjectPtr<UObject> handle)
        {
            View = view;
            Handle = handle;
        }

        public bool Enabled { get; private set; }
        private bool _ticking;

        public void Enable()
        {
            if (Enabled) return;
            Enabled = true;
            View.OnViewEnabled();
            if (Enabled && !_ticking && View is IFrameTickable tick)
            {
                tick.Register(View);
                _ticking = true;
            }
        }

        public void Disable()
        {
            if (!Enabled) return;
            Enabled = false;
            try
            {
                if (_ticking && View is IFrameTickable tick) tick.UnRegister(View);
            }
            finally
            {
                _ticking = false;
                View.OnViewDisabled();
            }
        }

        public AUIView View { get; }
        public TStrongObjectPtr<UObject> Handle { get; }
    }
}
