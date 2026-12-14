using ObFramework.Core;
using ObFramework.Core.Plugins;

namespace ObFramework.Test.Core.Plugins;

[TestFixture]
public class PluginHostTest
{
    public interface IClockContract
    {
        int Ticks { get; }
    }

    public sealed class CounterPlugin : IPlugin, IClockContract
    {
        private readonly List<string> _events;
        public int Stops { get; private set; }
        public int Ticks => 7;
        public CounterPlugin(List<string> events) => _events = events;
        public Task InitAsync(IPluginContext plugins, CancellationToken ct)
        {
            _events.Add("counter:init");
            return Task.CompletedTask;
        }
        public Task StopAsync(IPluginContext plugins)
        {
            Stops++;
            _events.Add("counter:stop");
            return Task.CompletedTask;
        }
    }

    public sealed class ConsumerPlugin : IPlugin
    {
        private readonly List<string> _events;
        public ConsumerPlugin(List<string> events) => _events = events;
        public Task InitAsync(IPluginContext plugins, CancellationToken ct)
        {
            Assert.That(plugins.Get<CounterPlugin>().Stops, Is.Zero);
            _events.Add("consumer:init");
            return Task.CompletedTask;
        }
        public Task StopAsync(IPluginContext plugins)
        {
            Assert.That(plugins.Get<CounterPlugin>().Stops, Is.Zero);
            _events.Add("consumer:stop");
            return Task.CompletedTask;
        }
    }

    [Test]
    public async Task StartsInSuppliedOrderAndStopsInReverseOnce()
    {
        var events = new List<string>();
        var counter = new CounterPlugin(events);
        // The CLI graph decides order; the host must not reorder.
        var host = new PluginHost(counter, new ConsumerPlugin(events));
        await host.StartAsync();
        Assert.That(host.Context.Get<CounterPlugin>(), Is.SameAs(counter));
        await host.StopAsync();
        await host.StopAsync();
        Assert.That(events, Is.EqualTo(new[] { "counter:init", "consumer:init", "consumer:stop", "counter:stop" }));
        Assert.That(counter.Stops, Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(() => host.Context.Get<CounterPlugin>());
    }

    [Test]
    public async Task ResolvesPluginByContractInterface()
    {
        var events = new List<string>();
        var counter = new CounterPlugin(events);
        var host = new PluginHost(counter, new ConsumerPlugin(events));
        await host.StartAsync();
        try
        {
            Assert.That(host.Context.Get<IClockContract>(), Is.SameAs(counter));
            Assert.That(host.Context.TryGet<IClockContract>(out var resolved), Is.True);
            Assert.That(resolved, Is.SameAs(counter));
            Assert.That(host.Context.TryGet<IDisposable>(out _), Is.False);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test]
    public async Task ThrowsClearExceptionWhenDependencyHasNotStarted()
    {
        var events = new List<string>();
        // Consumer first: CounterPlugin is registered but not ready yet.
        var host = new PluginHost(new ConsumerPlugin(events), new CounterPlugin(events));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () => await host.StartAsync());
        Assert.That(error!.Message, Does.Contain("not ready"));
        Assert.That(error.Message, Does.Contain("manifest.json dependencies or loadOrder"));
        // Only the consumer entered; its stop re-enters a not-ready dependency and is reported
        // through the cleanup error, so no lifecycle event completes.
        Assert.That(events, Is.Empty);
    }

    [Test]
    public async Task ExposesHostScopedPlatformServices()
    {
        var services = new PluginPlatformServices().Add<IClockContract>(new CounterPlugin(new List<string>()));
        var host = new PluginHost(services, new CounterPlugin(new List<string>()));
        await host.StartAsync();
        try
        {
            Assert.That(host.Context.GetService<IClockContract>(), Is.Not.Null);
            Assert.That(host.Context.GetService<IDisposable>(), Is.Null);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test]
    public void RejectsDuplicateServiceRegistration()
    {
        var services = new PluginPlatformServices().Add<IClockContract>(new CounterPlugin(new List<string>()));
        Assert.Throws<InvalidOperationException>(() => services.Add<IClockContract>(new CounterPlugin(new List<string>())));
    }
}
