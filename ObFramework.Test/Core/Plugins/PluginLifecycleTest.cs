using ObFramework.Core;
using ObFramework.Core.Plugins;
using static ObFramework.Test.Core.Plugins.PluginHostTest;

namespace ObFramework.Test.Core.Plugins;

[TestFixture]
public class PluginLifecycleTest
{
    private sealed class First { }
    private sealed class Second { }
    private sealed class Third { }

    public sealed class Plugin<T> : IPlugin
    {
        public Func<IPluginContext, CancellationToken, Task> Initialize { get; init; } = (_, _) => Task.CompletedTask;
        public Func<IPluginContext, Task> Stop { get; set; } = _ => Task.CompletedTask;
        public Task InitAsync(IPluginContext plugins, CancellationToken ct) => Initialize(plugins, ct);
        public Task StopAsync(IPluginContext plugins) => Stop(plugins);
    }

    [Test]
    public async Task BusinessContextWaitsForWholeHostAndOnlyEnabledPluginsAreVisible()
    {
        var entered = new TaskCompletionSource<bool>();
        var release = new TaskCompletionSource<bool>();
        var plugin = new Plugin<First>
        {
            Initialize = async (plugins, _) =>
            {
                entered.SetResult(true);
                await release.Task;
            }
        };
        var host = new PluginHost(plugin);
        var context = host.Context;
        Assert.Throws<InvalidOperationException>(() => context.Get<Plugin<First>>());
        var start = host.StartAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Throws<InvalidOperationException>(() => context.Get<Plugin<First>>());
        release.SetResult(true);
        await start;
        Assert.That(context.Get<Plugin<First>>(), Is.SameAs(plugin));
        Assert.Throws<InvalidOperationException>(() => context.Get<Plugin<Second>>());
        await host.StopAsync();
        Assert.Throws<InvalidOperationException>(() => context.Get<Plugin<First>>());
    }

    [Test]
    public async Task ShutdownWaitsForInitializationToUnwindBeforeCleanup()
    {
        var entered = new TaskCompletionSource<bool>();
        var unwinding = new TaskCompletionSource<bool>();
        var release = new TaskCompletionSource<bool>();
        var events = new List<string>();
        var host = new PluginHost(new Plugin<First>
        {
            Initialize = async (_, ct) =>
            {
                entered.SetResult(true);
                try { await Task.Delay(Timeout.Infinite, ct); }
                finally
                {
                    unwinding.SetResult(true);
                    await release.Task;
                    events.Add("init:unwound");
                }
            },
            Stop = _ => { events.Add("stop"); return Task.CompletedTask; }
        });
        var start = host.StartAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var stop = host.StopAsync();
        await unwinding.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(events, Is.Empty);
        Assert.That(stop.IsCompleted, Is.False);
        release.SetResult(true);
        await Assert.CatchAsync<OperationCanceledException>(async () => await start);
        await stop;
        Assert.That(events, Is.EqualTo(new[] { "init:unwound", "stop" }));
    }

    [Test]
    public async Task PluginCannotAccessAMissingDependencyDuringInitialization()
    {
        var events = new List<string>();
        var host = new PluginHost(new CounterPlugin(events), new Plugin<First>
        {
            Initialize = (plugins, _) =>
            {
                Assert.That(plugins.TryGet<Plugin<Second>>(out var missing), Is.False);
                plugins.Get<Plugin<Second>>();
                return Task.CompletedTask;
            }
        });
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () => await host.StartAsync());
        Assert.That(error!.Message, Does.Contain("not enabled"));
        Assert.That(events, Is.EqualTo(new[] { "counter:init", "counter:stop" }));
        await host.StopAsync();
    }
}
