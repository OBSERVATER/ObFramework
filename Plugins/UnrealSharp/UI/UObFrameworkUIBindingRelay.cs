using UnrealSharp.Attributes;
using UnrealSharp.Core;
using UnrealSharp.CoreUObject;
using UnrealSharp.SlateCore;

// Preserve this UClass identity. UnrealSharp generates relative UnrealSharp.Core and
// UnrealSharp.SlateCore names that collide with a containing UnrealSharp namespace.
namespace ObFramework.UMG;

// Unreal dynamic multicast delegates require a UFunction on a UObject. The project source
// generator can bind to these handwritten functions without depending on emitted UFunctions.
[UClass]
public partial class UObFrameworkUIBindingRelay : UObject
{
    internal Action? Clicked;
    internal Action<string>? TextChanged;
    internal Action<string>? TextCommitted;
    internal Action<bool>? CheckedChanged;
    internal Action<float>? ValueChanged;

    [UFunction]
    public void RelayClick() => Clicked?.Invoke();

    [UFunction]
    public void RelayTextChanged(FText text) => TextChanged?.Invoke(text.ToString());

    [UFunction]
    public void RelayTextCommitted(FText text, ETextCommit commitMethod) => TextCommitted?.Invoke(text.ToString());

    [UFunction]
    public void RelayCheckedChanged(bool value) => CheckedChanged?.Invoke(value);

    [UFunction]
    public void RelayValueChanged(float value) => ValueChanged?.Invoke(value);

    internal void ClearCallbacks()
    {
        Clicked = null;
        TextChanged = null;
        TextCommitted = null;
        CheckedChanged = null;
        ValueChanged = null;
    }
}
