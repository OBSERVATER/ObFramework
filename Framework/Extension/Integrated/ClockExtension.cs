using ObFramework.Core;
using ObFramework.Core.Frame;
using ObFramework.Core.Plugins;

namespace ObFramework.Extension.Integrated
{
    /// <summary>
    /// Registers architecture systems on the frame clock. The framework resolves the clock through
    /// <see cref="IFrameClock"/>, so this file has no compile-time dependency on the Clock plugin.
    /// Clock-specific helpers live with the plugin in ObFramework.Plugins.Core.
    /// </summary>
    public static class ClockExtension
    {
        public static void Register(this IFrameTickable tickable, ICanGetPlugin self)
            => self.GetPlugin<IFrameClock>().RegisterTickable(tickable);
        public static void UnRegister(this IFrameTickable tickable, ICanGetPlugin self)
            => self.GetPlugin<IFrameClock>().UnRegisterTickable(tickable);
    }
}
