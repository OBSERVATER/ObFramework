using ObFramework.Plugins.UI;
using UnrealSharp.UMG;

namespace ObFramework.Plugins.UnrealSharp.UI;

/// <summary>
/// UnrealSharp engine window (VC) for one UI instance. It carries only engine identity: the native
/// <see cref="UUserWidget"/>, the <see cref="EUILevel"/> that selects the UIRoot canvas and the owning
/// architecture. Business state and lifecycle live on the paired engine-independent
/// <see cref="AUIView"/>; UIManager drives that lifecycle and the adapter must not forward
/// <c>Init/Open/Close</c> calls to the widget.
/// </summary>
public abstract partial class AUIWindow : AUIComponent, IUIWindow
{
    /// <summary>UIRoot canvas used to parent this widget.</summary>
    public abstract EUILevel Level { get; }
}
