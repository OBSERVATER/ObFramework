using UnrealSharp.Attributes;
using UnrealSharp.Engine;
using UnrealSharp.UnrealSharpCore;

namespace ObFramework.Adapter.UnrealSharp.UI;

[UClass]
public partial class UObFrameworkLocalPlayerSubsystem : UCSLocalPlayerSubsystem
{
    internal event Action<APlayerController>? ControllerChanged;

    public override bool PlayerControllerChanged(APlayerController newPlayerController)
    {
        ControllerChanged?.Invoke(newPlayerController);
        return true;
    }
}
