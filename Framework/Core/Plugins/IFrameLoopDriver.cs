namespace ObFramework.Core.Plugins
{
    /// <summary>
    /// Engine frame loop driver. The framework owns startup ordering; the engine waits for a live
    /// <see cref="IFrameClock"/> before delivering frames and unsubscribes on stop.
    /// </summary>
    public interface IFrameLoopDriver
    {
        void Bind(IFrameClock clock);
        void Unbind();
    }

    /// <summary>Full application driver lifecycle used by <see cref="PluginApplication"/>.</summary>
    public interface IApplicationFrameLoopDriver : IFrameLoopDriver
    {
        void BeginStartup(System.Threading.CancellationToken stopping);
        // Called after Architecture is ready and before Bind.
        void Prepare(IArchitecture architecture);
        // Called after frame delivery stops and tracked work drains, while Architecture and plugins are still available.
        System.Threading.Tasks.Task ReleaseAsync();
    }
}
