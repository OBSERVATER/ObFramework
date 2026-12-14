using ObFramework.Adapter.UnrealSharp.Diagnostics;
using ObFramework.Core;
using ObFramework.Core.Plugins;
using ObFramework.Core.Plugins.Platform;
using UnrealSharp.Attributes;
using UnrealSharp.Engine;
using UnrealSharp.UnrealSharpCore;
#if WITH_EDITOR
using UnrealSharp.LevelEditor;
#endif

namespace ObFramework.Adapter.UnrealSharp.Core;

[UClass]
public partial class UObFrameworkSubsystem : UCSGameInstanceSubsystem, IFrameLoopDriver
{
    private const float FixedStep = 0.02f;
    private const int MaxFixedStepsPerFrame = 4;
    private static readonly object LifecycleGate = new();
    private static UObFrameworkSubsystem? _activeSubsystem;

    private IFrameClock? _clock;
    private Func<bool>? _canContinue;
    private float _accumulator;

    private volatile StartupRequest? _pendingStartup;
    private TaskCompletionSource? _shutdown;
    private int _gameThreadId;
    private bool _startRequested;
    private bool _startingApplication;
    private bool _shutdownStarted;
    private bool _deinitialized;
    private volatile bool _closed;
    private bool _quitRequested;
    private int _shutdownErrorLogged;
#if WITH_EDITOR
    private bool _isPlayInEditor;
#endif

    public PluginApplication? Application { get; private set; }
    internal bool IsStopping => _closed;

    public override void Initialize(FSubsystemCollectionBaseRef collection)
    {
        base.Initialize(collection);
        _gameThreadId = Environment.CurrentManagedThreadId;
        IsTickable = true;
    }

    public Task StartAsync(PluginApplication application)
    {
        ArgumentNullException.ThrowIfNull(application);
        return StartAsync(() => application);
    }

    internal Task StartAsync(Func<PluginApplication> createApplication)
    {
        var request = new StartupRequest(createApplication);
        lock (LifecycleGate)
        {
            if (_startRequested || _closed)
                throw new InvalidOperationException("Subsystem can only start one application.");
            if (_activeSubsystem is { _closed: false })
                throw new InvalidOperationException("Another Unreal GameInstance already owns the ObFramework application.");

            _startRequested = true;
            _pendingStartup = request;
        }
        return request.Completion.Task;
    }

    private void TryStart()
    {
        if (_pendingStartup == null || World is not { IsDestroyed: false } world)
            return;

        StartupRequest request;
        lock (LifecycleGate)
        {
            if (_closed || _pendingStartup == null || _activeSubsystem is { _closed: true })
                return;

            request = _pendingStartup;
            _pendingStartup = null;
            if (_activeSubsystem != null)
            {
                request.Completion.SetException(new InvalidOperationException(
                    "Another Unreal GameInstance already owns the ObFramework application."));
                return;
            }

            _activeSubsystem = this;
            _startingApplication = true;
        }

        _ = StartCoreAsync(request, world);
    }

    private async Task StartCoreAsync(StartupRequest request, UWorld world)
    {
        try
        {
            Task? startup;
            try
            {
                if (_closed)
                    throw new OperationCanceledException();
#if WITH_EDITOR
                _isPlayInEditor = world.WorldType == ECSWorldType.PIE;
#endif
                var application = request.CreateApplication()
                    ?? throw new InvalidOperationException("The launcher did not create an application.");
                Application = application;
                application.AddPlatformService<IPlatformLogSink>(UnrealDiagnostics.CreateLogSink());
                application.AddPlatformService<IPlatformPaths>(UnrealDiagnostics.CreatePlatformPaths());
                startup = null;
                if (!_closed)
                {
                    try { startup = application.StartAsync(this, null, RequestPlatformExit); }
                    catch
                    {
                        Application = null;
                        throw;
                    }
                }
            }
            finally
            {
                // Reentrant stop requests wait for the factory and the synchronous portion of startup.
                _startingApplication = false;
                if (_closed)
                    StartShutdown();
            }

            if (startup != null)
                await startup;
            if (_closed)
                throw new OperationCanceledException();
            request.Completion.SetResult();
        }
        catch (OperationCanceledException) when (_closed)
        {
            request.Completion.SetCanceled();
        }
        catch (Exception error)
        {
            await ObserveCleanupAsync(StopAsync());
            request.Completion.SetException(error);
        }
    }

    public Task StopAsync() => BeginShutdown(requestQuit: false);

    private void RequestPlatformExit() => _ = BeginShutdown(requestQuit: true);

    private Task BeginShutdown(bool requestQuit)
    {
        TaskCompletionSource shutdown;
        lock (LifecycleGate)
        {
            if (_shutdown != null)
                return _shutdown.Task;

            shutdown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _shutdown = shutdown;
            _quitRequested = requestQuit;
            _closed = true;
            _pendingStartup?.Completion.SetCanceled();
            _pendingStartup = null;
        }

        // A quit request can originate from a frame callback. Start cleanup after it returns.
        if (!requestQuit && Environment.CurrentManagedThreadId == _gameThreadId)
            StartShutdown();
        return shutdown.Task;
    }

    private void StartShutdown()
    {
        if (_startingApplication || _shutdownStarted || _shutdown == null)
            return;
        _shutdownStarted = true;
        Unbind();
        _ = StopCoreAsync(_shutdown);
    }

    private async Task StopCoreAsync(TaskCompletionSource shutdown)
    {
        Exception? failure = null;
        try
        {
            if (Application is { } application)
                await application.StopAsync();
        }
        catch (Exception error)
        {
            failure = error;
        }
        finally
        {
            lock (LifecycleGate)
            {
                Application = null;
                if (ReferenceEquals(_activeSubsystem, this))
                    _activeSubsystem = null;

                if (failure == null)
                    shutdown.SetResult();
                else
                    shutdown.SetException(failure);
            }
        }
    }

    private void CompleteNativeShutdown()
    {
        if (_deinitialized || _shutdown?.Task is not { IsCompleted: true } shutdown)
            return;

        IsTickable = false;
        if (!_quitRequested)
            return;
        _quitRequested = false;

        if (shutdown.Exception is { } shutdownError)
            LogShutdownError(shutdownError);

        try
        {
#if WITH_EDITOR
            if (_isPlayInEditor)
            {
                GetEditorSubsystem<ULevelEditorSubsystem>().EditorRequestEndPlay();
                return;
            }
#endif
            SystemLibrary.ExecuteConsoleCommand("quit", null);
        }
        catch (Exception error)
        {
            ObFLog.LogError(error.ToString());
        }
    }

    public void Bind(IFrameClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (_closed)
            throw new OperationCanceledException();
        if (_clock != null)
            throw new InvalidOperationException("Unreal frame loop cannot be bound twice.");
        _clock = clock;
        _canContinue = () => !_closed && ReferenceEquals(_clock, clock);
        _accumulator = 0;
    }

    public void Unbind()
    {
        _clock = null;
        _canContinue = null;
        _accumulator = 0;
    }

    public override void Tick(float deltaSeconds)
    {
        base.Tick(deltaSeconds);
        TryStart();
        if (_closed)
        {
            StartShutdown();
            CompleteNativeShutdown();
            return;
        }

        var clock = _clock;
        var canContinue = _canContinue;
        if (clock == null || canContinue == null)
            return;

        var elapsed = Math.Clamp(deltaSeconds, 0f, FixedStep * MaxFixedStepsPerFrame);
        _accumulator += elapsed;
        var steps = 0;
        while (_accumulator >= FixedStep && steps < MaxFixedStepsPerFrame)
        {
            _accumulator -= FixedStep;
            clock.DispatchFixed(canContinue);
            if (!canContinue())
                return;
            steps++;
        }
        if (steps == MaxFixedStepsPerFrame && _accumulator >= FixedStep)
            _accumulator = 0;

        clock.DispatchUpdate(deltaSeconds, canContinue);
        if (canContinue())
            clock.DispatchLate(canContinue);
    }

    public override void Deinitialize()
    {
        _deinitialized = true;
        IsTickable = false;
        _ = ObserveCleanupAsync(StopAsync());
        StartShutdown();
        base.Deinitialize();
    }

    private async Task ObserveCleanupAsync(Task cleanup)
    {
        try { await cleanup; }
        catch (Exception error) { LogShutdownError(error); }
    }

    private void LogShutdownError(Exception error)
    {
        if (Interlocked.Exchange(ref _shutdownErrorLogged, 1) == 0)
            ObFLog.LogError(error.ToString());
    }

    private sealed record StartupRequest(Func<PluginApplication> CreateApplication)
    {
        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
