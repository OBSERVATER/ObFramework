using ObFramework.Core.Frame;

namespace ObFramework.Core.Plugins
{
    /// <summary>
    /// Minimal frame clock contract consumed by <see cref="PluginApplication"/> and by engine frame
    /// loop drivers. The clock implementation lives in a plugin assembly; the framework only depends
    /// on this seam so it never references a concrete plugin.
    /// </summary>
    public interface IFrameClock
    {
        int Tick { get; }
        float TickInterval { get; }

        /// <summary>Registers a tickable for the update/fixed/late/logic phases it implements.</summary>
        void RegisterTickable(IFrameTickable tickable);

        /// <summary>Unregisters a previously registered tickable.</summary>
        void UnRegisterTickable(IFrameTickable tickable);

        /// <summary>Advances accumulation time and dispatches the update phases.</summary>
        void DispatchUpdate(float dt, System.Func<bool>? canContinue = null);

        /// <summary>Dispatches the fixed phase.</summary>
        void DispatchFixed(System.Func<bool>? canContinue = null);

        /// <summary>Dispatches the late phase.</summary>
        void DispatchLate(System.Func<bool>? canContinue = null);
    }
}
