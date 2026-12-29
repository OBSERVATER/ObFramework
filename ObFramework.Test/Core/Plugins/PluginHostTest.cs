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

    private class AlternateClock : IPlugin, IClockContract
    {
        public int Ticks => 9;
        public Task InitAsync(IPluginContext plugins, CancellationToken ct) => Task.CompletedTask;
        public Task StopAsync(IPluginContext plugins) => Task.CompletedTask;
    }

    private sealed class DeclaredClock : AlternateClock, IPluginWithContract
    {
        public Type Contract { get; init; } = typeof(IClockContract);
    }

    [Test]
    public async Task ExactTypeWinsWhileUndeclaredContractsKeepFirstProvider()
    {
        var derived = new DerivedClock();
        var exact = new AlternateClock();
        var host = new PluginHost(derived, exact);
        await host.StartAsync();
        Assert.That(host.Context.Get<AlternateClock>(), Is.SameAs(exact));
        Assert.That(host.Context.Get<IClockContract>(), Is.SameAs(derived));
        await host.StopAsync();
    }

    private sealed class DerivedClock : AlternateClock { }

    [Test]
    public async Task RejectsDuplicateTypesAndAmbiguousOrInvalidContractsBeforeInit()
    {
        var events = new List<string>();
        var counter = new CounterPlugin(events);
        foreach (var (other, message) in new (IPlugin, string)[]
        {
            (new CounterPlugin(events), "Duplicate plugin"),
            (new DeclaredClock(), "Ambiguous plugin contract"),
            (new DeclaredClock { Contract = typeof(IDisposable) }, "Invalid plugin contract"),
            (new DeclaredClock { Contract = null! }, "Invalid plugin contract")
        })
        {
            var host = new PluginHost(counter, other);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync());
            Assert.That(error!.Message, Does.Contain(message));
            await host.StopAsync();
        }
        Assert.That(events, Is.Empty);
    }

    private sealed class OtherClock : ObFramework.Plugins.Clock.ClockPlugin { }

    [Test]
    public async Task RejectsAmbiguousFrameClockBeforeEnteringAnyPlugin()
    {
        var events = new List<string>();
        var host = new PluginHost(new CounterPlugin(events), new OtherClock(), new ObFramework.Plugins.Clock.ClockPlugin());
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync());
        Assert.That(error!.Message, Does.Contain(nameof(IFrameClock)));
        Assert.That(events, Is.Empty);
        await host.StopAsync();
    }

    private sealed class PendingPlugin : IPlugin
    {
        public int Stops;
        public async Task InitAsync(IPluginContext plugins, CancellationToken ct)
        {
            Assert.That(plugins.TryGet<AlternateClock>(out _), Is.False);
            await Task.Delay(Timeout.Infinite, ct);
        }

        public Task StopAsync(IPluginContext plugins)
        {
            Assert.That(plugins.TryGet<CounterPlugin>(out _), Is.True);
            Stops++;
            return Task.CompletedTask;
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task CancellationDuringInitRollsBackWithEarlierDependenciesAvailable(bool external)
    {
        using var cancellation = new CancellationTokenSource();
        var counter = new CounterPlugin(new List<string>());
        var pending = new PendingPlugin();
        var host = new PluginHost(counter, pending, new AlternateClock());
        var start = host.StartAsync(cancellation.Token);
        Assert.That(start.IsCompleted, Is.False);
        if (external) cancellation.Cancel();
        var stops = new Task[16];
        Parallel.For(0, stops.Length, i => stops[i] = host.StopAsync());
        await Assert.CatchAsync<OperationCanceledException>(() => start.WaitAsync(TimeSpan.FromSeconds(5)));
        await Task.WhenAll(stops).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(stops, Has.All.SameAs(host.StopAsync()));
        Assert.That(pending.Stops, Is.EqualTo(1));
        Assert.That(counter.Stops, Is.EqualTo(1));
        Assert.That(host.Context.TryGet<CounterPlugin>(out _), Is.False);
    }

    private sealed class FailingStop<T> : IPlugin
    {
        public Task InitAsync(IPluginContext plugins, CancellationToken ct) => Task.CompletedTask;
        public Task StopAsync(IPluginContext plugins) => throw new ApplicationException(typeof(T).Name);
    }

    [Test]
    public async Task NormalShutdownSharesAllFailuresInReverseOrder()
    {
        var counter = new CounterPlugin(new List<string>());
        var host = new PluginHost(counter, new FailingStop<int>(), new FailingStop<string>());
        Assert.That(host.StartAsync().IsCompletedSuccessfully, Is.True);
        var stop = host.StopAsync();
        var error = await Assert.ThrowsAsync<AggregateException>(() => stop);
        Assert.That(error!.InnerExceptions.Select(e => e.Message), Is.EqualTo(new[] { "String", "Int32" }));
        Assert.That(host.StopAsync(), Is.SameAs(stop));
        Assert.That(counter.Stops, Is.EqualTo(1));
    }

    private sealed class ShutdownProbe(List<string> events) : IPlugin
    {
        public PluginHost Host { get; set; } = null!;
        public Task? Shutdown { get; private set; }
        private bool _stopping;
        public Task? NestedStop { get; private set; }
        public bool Fail { get; init; }

        public Task InitAsync(IPluginContext plugins, CancellationToken ct)
        {
            events.Add("probe:init");
            if (Fail) throw new InvalidOperationException("init failed");
            Shutdown = Host.StopAsync();
            ct.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        public Task StopAsync(IPluginContext plugins)
        {
            events.Add("probe:stop");
            if (Fail) throw new ApplicationException("cleanup failed");
            if (!_stopping)
            {
                _stopping = true;
                NestedStop = Host.StopAsync();
            }
            return Task.CompletedTask;
        }
    }

    [Test]
    public async Task ShutdownDuringInitSharesStopAndRollsBackOnce()
    {
        var events = new List<string>();
        var probe = new ShutdownProbe(events);
        var host = probe.Host = new PluginHost(new CounterPlugin(events), probe, new ConsumerPlugin(events));
        await Assert.CatchAsync<OperationCanceledException>(() => host.StartAsync());
        await host.StopAsync();
        Assert.That(probe.Shutdown, Is.SameAs(host.StopAsync()));
        Assert.That(probe.NestedStop, Is.SameAs(probe.Shutdown));
        Assert.That(events, Is.EqualTo(new[] { "counter:init", "probe:init", "probe:stop", "counter:stop" }));
    }

    [Test]
    public async Task RollbackPreservesStartupErrorAndContinuesAfterCleanupFailure()
    {
        var events = new List<string>();
        var host = new PluginHost(new CounterPlugin(events), new ShutdownProbe(events) { Fail = true });
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync());
        Assert.That(error!.Message, Is.EqualTo("init failed"));
        var cleanup = (AggregateException)error.Data["PluginCleanupErrors"]!;
        Assert.That(cleanup.InnerExceptions.Single().Message, Is.EqualTo("cleanup failed"));
        await host.StopAsync();
        Assert.That(events, Is.EqualTo(new[] { "counter:init", "probe:init", "probe:stop", "counter:stop" }));
    }
}
