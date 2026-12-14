using ObFramework.Adapter.UnrealSharp.Diagnostics;
using ObFramework.Core;
using ObFramework.Core.Plugins;
using UnrealSharp.Attributes;
using UnrealSharp.Engine;

namespace ObFramework.Adapter.UnrealSharp.Core;

[UClass(ClassFlags.Abstract)]
public partial class AGameLauncher : AActor
{
    protected virtual PluginApplication CreateApplication() =>
        throw new NotImplementedException($"{GetType().Name} must override CreateApplication.");

    public override void BeginPlay()
    {
        base.BeginPlay();
        _ = LaunchAsync();
    }

    private async Task LaunchAsync()
    {
        UObFrameworkSubsystem? subsystem = null;
        Task? startup = null;
        try
        {
            subsystem = GetGameInstanceSubsystem<UObFrameworkSubsystem>()
                ?? throw new InvalidOperationException("The game instance has no ObFramework subsystem.");
            startup = subsystem.StartAsync(() =>
            {
                if (IsDestroyed)
                    throw new InvalidOperationException("The Bootstrap launcher was destroyed before application startup.");
                return CreateApplication();
            });
            await startup;
        }
        catch (OperationCanceledException) when (subsystem?.IsStopping == true && startup?.IsCanceled == true) { }
        catch (Exception error) { ObFLog.LogError(error.ToString()); }
    }
}
