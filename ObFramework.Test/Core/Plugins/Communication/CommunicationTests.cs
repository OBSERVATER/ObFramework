using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using MessagePack;
using ObFramework.Extension;
using VContainer;
using ObFramework.Core.Plugins;
using ObFramework.Core.Service;
using ObFramework.Plugins.Communication;

namespace ObFramework.Test.Core.Plugins.Communication;

[TestFixture]
public sealed class CommunicationTests
{
    [MessagePackObject]
    public sealed class Notice : IMessage
    {
        [IgnoreMember] public string MessageId => "tests.notice";
        [MessagePack.Key(0)] public int Value { get; set; }
    }

    [MessagePackObject]
    public sealed class Echo : IRequest<Reply>
    {
        [IgnoreMember] public string MessageId => "tests.echo";
        [MessagePack.Key(0)] public int Value { get; set; }
    }

    // Models a peer with different generated CLR names but the same schema and route.
    [MessagePackObject]
    public sealed class RenamedEcho : IRequest<Reply>
    {
        [IgnoreMember] public string MessageId => "tests.echo";
        [MessagePack.Key(0)] public int Value { get; set; }
    }

    [MessagePackObject]
    public sealed class Reply : IMessage
    {
        [IgnoreMember] public string MessageId => "tests.reply";
        [MessagePack.Key(0)] public int Value { get; set; }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static CommunicationHandlers Routes(int offset, ConcurrentQueue<int> received)
    {
        var handlers = new CommunicationHandlers();
        handlers.On<Notice>("tests.notice", (notice, _) =>
        {
            received.Enqueue(notice.Value);
            return Task.CompletedTask;
        });
        handlers.On<Echo, Reply>("tests.echo", (echo, _) => Task.FromResult(new Reply { Value = offset + echo.Value }));
        return handlers;
    }

    [Test]
    public async Task ConcurrentClientsUseTheirOwnEndpointsAndDoNotBridgeLocalEvents()
    {
        var services = new ContainerBuilder();
        services.RegisterNuGetMessagePipe();
        using var local = services.Build();
        using var events = new EventBus(local.Resolve<MessagePipe.EventFactory>());
        var localEvents = new ConcurrentQueue<int>();
        using var subscription = events.Register<Notice>(n => localEvents.Enqueue(n.Value));
        var receivedA = new ConcurrentQueue<int>();
        var receivedB = new ConcurrentQueue<int>();
        var portA = FreePort();
        using var serverA = new CommunicationServer(portA, Routes(100, receivedA));
        var portB = FreePort();
        using var serverB = new CommunicationServer(portB, Routes(200, receivedB));
        using var clientA = new CommunicationConnection(portA);
        using var clientB = new CommunicationConnection(portB);
        events.Send(new Notice { Value = 3 });
        await Task.WhenAll(clientA.Send(new Notice { Value = 1 }), clientB.Send(new Notice { Value = 2 }));
        var replies = await Task.WhenAll(Enumerable.Range(0, 32).Select(i =>
            (i % 2 == 0 ? clientA : clientB).Call<Reply>(new RenamedEcho { Value = i })));
        Assert.That(replies.Select(r => r.Value), Is.EqualTo(Enumerable.Range(0, 32).Select(i => i + (i % 2 == 0 ? 100 : 200))));
        Assert.That(receivedA, Is.EqualTo(new[] { 1 }));
        Assert.That(receivedB, Is.EqualTo(new[] { 2 }));
        Assert.That(localEvents, Is.EqualTo(new[] { 3 }));
    }

    [Test]
    public async Task UnknownAndThrowingHandlersFailOnlyTheirOwnRequest()
    {
        var port = FreePort();
        var handlers = new CommunicationHandlers();
        handlers.On<Echo, Reply>("tests.echo", (echo, _) => echo.Value < 0
            ? throw new KeyNotFoundException("private implementation detail")
            : Task.FromResult(new Reply { Value = echo.Value }));
        Assert.Throws<InvalidOperationException>(() =>
            handlers.On<RenamedEcho, Reply>("tests.echo", (_, _) => Task.FromResult(new Reply())));
        using var server = new CommunicationServer(port, handlers);
        using var client = new CommunicationConnection(port);
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => client.Send(new Notice()));
        Assert.That(missing!.Message, Does.Contain("No handler"));
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => client.Call<Reply>(new Echo { Value = -1 }));
        Assert.That(failure!.Message, Does.Contain("Remote handler failed").And.Not.Contain("private implementation detail"));
        Assert.That((await client.Call<Reply>(new Echo { Value = 42 })).Value, Is.EqualTo(42));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task EndingTheLocalWaitDoesNotCancelServerWorkOrConfuseLateResponses(bool timeout)
    {
        var port = FreePort();
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handlers = new CommunicationHandlers();
        handlers.On<Echo, Reply>("tests.echo", async (echo, ct) =>
        {
            entered.TrySetResult(ct);
            await release.Task;
            return new Reply { Value = echo.Value };
        });
        using var server = new CommunicationServer(port, handlers);
        using var client = new CommunicationConnection(port, TimeSpan.FromSeconds(timeout ? 1 : 10));
        using var cancel = new CancellationTokenSource();
        var pending = client.Call<Reply>(new Echo { Value = 11 }, cancel.Token);
        try
        {
            var serverToken = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (timeout)
                await Assert.ThrowsAsync<TimeoutException>(() => pending);
            else
            {
                cancel.Cancel();
                await Assert.CatchAsync<OperationCanceledException>(() => pending);
            }
            Assert.That(serverToken.IsCancellationRequested, Is.False);
        }
        finally
        {
            release.TrySetResult();
        }
        Assert.That((await client.Call<Reply>(new Echo { Value = 22 })).Value, Is.EqualTo(22));
    }

    [Test]
    public async Task PluginStartupIsPassiveAndShutdownReleasesOwnedEndpoints()
    {
        var plugin = new CommunicationPlugin();
        var host = new PluginHost(plugin);
        var port = FreePort();
        Assert.Throws<InvalidOperationException>(() => plugin.Connect(port));
        static int DefaultListeners() => System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties()
            .GetActiveTcpListeners().Count(ep => ep.Port == 32523);
        int before = DefaultListeners();
        await host.StartAsync();
        CommunicationConnection connection;
        try
        {
            Assert.That(DefaultListeners(), Is.EqualTo(before));
            plugin.Listen(port, Routes(0, new()));
            connection = plugin.Connect(port);
            Assert.That((await connection.Call<Reply>(new Echo { Value = 7 })).Value, Is.EqualTo(7));
        }
        finally
        {
            await host.StopAsync();
        }
        await Assert.ThrowsAsync<ObjectDisposedException>(() => connection.Send(new Notice()));
        using var rebound = new CommunicationServer(port, Routes(1, new()));
        using var independent = new CommunicationConnection(port);
        Assert.That((await independent.Call<Reply>(new Echo { Value = 7 })).Value, Is.EqualTo(8));
    }

    [Test]
    public async Task DisconnectFailsPendingCallsAndANewConnectionCanReuseThePort()
    {
        var handlers = new CommunicationHandlers();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        handlers.On<Echo, Reply>("tests.echo", async (_, _) =>
        {
            started.TrySetResult();
            await finish.Task;
            return new Reply();
        });
        var port = FreePort();
        using var server = new CommunicationServer(port, handlers);
        using var client = new CommunicationConnection(port);
        try
        {
            var call = client.Call<Echo, Reply>(new Echo());
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            server.Dispose();
            await Assert.ThrowsAsync<InvalidOperationException>(() => call);
        }
        finally
        {
            finish.TrySetResult();
        }
        using var fresh = new CommunicationServer(port, Routes(10, new()));
        using var other = new CommunicationConnection(port);
        Assert.That((await other.Call<Echo, Reply>(new Echo { Value = 7 })).Value, Is.EqualTo(17));
    }

}
