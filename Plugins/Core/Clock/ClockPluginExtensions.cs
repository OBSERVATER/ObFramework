using System;
using ObFramework.Integrated.Clock;

namespace ObFramework.Extension.Integrated
{
    /// <summary>Convenience helpers that require the concrete Clock plugin type.</summary>
    public static class ClockPluginExtensions
    {
        public static float Elapsed(this ClockPlugin clock, int startTick)
            => (clock.Tick - startTick) * clock.TickInterval;
        public static float Remaining(this ClockPlugin clock, int endTick)
            => Math.Max(0, endTick - clock.Tick) * clock.TickInterval;
        public static int ToTicks(this ClockPlugin clock, float seconds)
            => (int)Math.Ceiling(seconds / (double)clock.TickInterval);
    }
}
