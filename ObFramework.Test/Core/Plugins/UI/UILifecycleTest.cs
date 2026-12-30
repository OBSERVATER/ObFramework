using ObFramework.Core;
using ObFramework.Core.Plugins;
using ObFramework.Plugins.UI;

namespace ObFramework.Test.Core.UI;

[TestFixture]
public class UILifecycleTest
{
    private static async Task<PluginHost> StartAsync(TestUIAdapter adapter, int capacity = 1)
    {
        var host = new PluginHost(new TestUIPlugin(adapter, capacity));
        await host.StartAsync();
        return host;
    }

    [Test]
    public async Task CommandlessWindowKeepsEveryCallbackAcrossCacheCycles()
    {
        var adapter = new TestUIAdapter().Map<FirstView>();
        var host = await StartAsync(adapter);
        try
        {
            var ui = host.Context.Get<AUIPlugin>();
            var view = await ui.OpenAsync<FirstView>();
            for (var i = 1; i <= 10; i++)
            {
                Assert.That(view!.CountOf("open"), Is.EqualTo(i));
                Assert.That(ui.Close(view), Is.True);
                Assert.That(view.CountOf("close"), Is.EqualTo(i));
                if (i < 10)
                    Assert.That(await ui.OpenAsync<FirstView>(), Is.SameAs(view));
            }
            Assert.That(view!.CountOf("init"), Is.EqualTo(1));
            await host.StopAsync();
            Assert.That(view.CountOf("destroy"), Is.EqualTo(1));
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test]
    public async Task OnInitRunsOnceAndOnOpenRunsOnEveryOpenIncludingCacheReuse()
    {
        var adapter = new TestUIAdapter().Map<FirstView>().Map<SecondView>();
        var host = await StartAsync(adapter);
        try
        {
            var ui = host.Context.Get<AUIPlugin>();
            var firstData = new TestData("first");
            var view = await ui.OpenAsync<FirstView>(data: firstData);
            Assert.That(view!.CountOf("init"), Is.EqualTo(1));
            Assert.That(view.CountOf("open"), Is.EqualTo(1));
            Assert.That(view.LastOpenData, Is.SameAs(firstData));

            var secondData = new TestData("second");
            var reopened = await ui.OpenAsync<FirstView>(EUIOpenMode.Single, secondData);
            Assert.That(reopened, Is.SameAs(view));
            Assert.That(view.CountOf("init"), Is.EqualTo(1));
            Assert.That(view.CountOf("open"), Is.EqualTo(2));
            Assert.That(view.LastOpenData, Is.SameAs(secondData));

            Assert.That(ui.Close(view), Is.True);
            Assert.That(view.CountOf("close"), Is.EqualTo(1));

            var cached = await ui.OpenAsync<FirstView>(EUIOpenMode.Multiple);
            Assert.That(cached, Is.SameAs(view));
            Assert.That(view.CountOf("init"), Is.EqualTo(1));
            Assert.That(view.CountOf("open"), Is.EqualTo(3));

            var thirdData = new TestData("third");
            await ui.OpenAsync<SecondView>(data: thirdData);
            // The earlier closed FirstView is still cached until another cache entry needs space.
            Assert.That(view.CountOf("destroy"), Is.Zero);
            await host.StopAsync();
            Assert.That(adapter.ReleasedCount, Is.EqualTo(2));
            Assert.That(view.CountOf("destroy"), Is.EqualTo(1));
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test]
    public async Task CloseIsManagedLifecycleAndNativeActivationIsNotDrivenByTheManager()
    {
        var adapter = new TestUIAdapter().Map<FirstView>();
        var host = await StartAsync(adapter);
        try
        {
            var ui = host.Context.Get<AUIPlugin>();
            var view = await ui.OpenAsync<FirstView>();
            ui.Close(view);
            Assert.That(view!.CountOf("enabled"), Is.Zero);
            Assert.That(view.CountOf("disabled"), Is.Zero);
            Assert.That(view.CountOf("close"), Is.EqualTo(1));
            Assert.That(ui.TryGet<FirstView>(out _), Is.False);
            Assert.That(adapter.OpenedCount, Is.EqualTo(1));
            Assert.That(adapter.ClosedCount, Is.EqualTo(1));
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test]
    public async Task OnDestroyRunsOnlyWhenTheBindingOwnerReleasesTheView()
    {
        var adapter = new TestUIAdapter().Map<FirstView>().Map<SecondView>();
        var host = await StartAsync(adapter);
        try
        {
            var ui = host.Context.Get<AUIPlugin>();
            var view = await ui.OpenAsync<FirstView>();
            ui.Close(view);
            ui.Close(view);
            Assert.That(view!.CountOf("destroy"), Is.Zero);
            Assert.That(view.CountOf("close"), Is.EqualTo(1));

            var second = await ui.OpenAsync<SecondView>();
            ui.Close(second);
            // Capacity 1: caching SecondView evicted and released the cached FirstView pair.
            Assert.That(view.CountOf("destroy"), Is.EqualTo(1));
            view.Dispose();
            Assert.That(view.CountOf("destroy"), Is.EqualTo(1));
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test]
    public async Task FailedOpenReleasesThePartialPairAndNeverCachesIt()
    {
        var adapter = new TestUIAdapter().Map<FirstView>();
        adapter.FailOpenTimes = 1;
        var host = await StartAsync(adapter);
        try
        {
            var ui = host.Context.Get<AUIPlugin>();
            var error = await Assert.ThrowsAsync<InvalidOperationException>(async () => await ui.OpenAsync<FirstView>());
            Assert.That(error!.Message, Does.Contain("fake open failure"));
            Assert.That(adapter.ReleasedCount, Is.EqualTo(1));
            Assert.That(((TestView)adapter.Released[0].View).CountOf("destroy"), Is.EqualTo(1));
            Assert.That(ui.TryGet<FirstView>(out _), Is.False);

            var view = await ui.OpenAsync<FirstView>();
            Assert.That(view, Is.Not.Null);
            Assert.That(adapter.CreatedCount, Is.EqualTo(2));
            Assert.That(view!.CountOf("init"), Is.EqualTo(1));
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test]
    public async Task FailedCreateLeavesNoCacheEntryAndCanBeRetried()
    {
        var adapter = new TestUIAdapter().Map<FirstView>();
        adapter.FailCreateTimes = 1;
        var host = await StartAsync(adapter);
        try
        {
            var ui = host.Context.Get<AUIPlugin>();
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await ui.OpenAsync<FirstView>());
            Assert.That(ui.TryGet<FirstView>(out _), Is.False);
            var view = await ui.OpenAsync<FirstView>();
            Assert.That(view, Is.Not.Null);
            Assert.That(view!.CountOf("init"), Is.EqualTo(1));
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test]
    public async Task NonCommonWindowsCannotBePushedOntoTheStack()
    {
        var adapter = new TestUIAdapter().Map<FirstView>();
        adapter.Level = EUILevel.Overlay;
        var host = await StartAsync(adapter);
        try
        {
            var ui = host.Context.Get<AUIPlugin>();
            var overlay = await ui.OpenAsync<FirstView>();
            Assert.Throws<InvalidOperationException>(() => ui.Push(overlay!));
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test]
    public async Task StackReconstructsEvictedWindowsFromTypeModeAndData()
    {
        var adapter = new TestUIAdapter().Map<FirstView>().Map<SecondView>();
        var host = await StartAsync(adapter);
        try
        {
            var ui = host.Context.Get<AUIPlugin>();
            var data = new TestData("stack");
            var first = await ui.OpenAsync<FirstView>(data: data);
            ui.Push(first!);
            Assert.That(ui.TryGet<FirstView>(out _), Is.False);

            var second = await ui.OpenAsync<SecondView>();
            Assert.That(second, Is.Not.Null);
            ui.Close(second);
            // Caching SecondView evicted and released the pushed FirstView pair.
            Assert.That(first!.CountOf("destroy"), Is.EqualTo(1));

            var popped = await ui.Pop<FirstView>();
            Assert.That(popped, Is.Not.Null);
            Assert.That(popped, Is.Not.SameAs(first));
            Assert.That(popped!.LastOpenData, Is.SameAs(data));
            Assert.That(popped.CountOf("init"), Is.EqualTo(1));
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test]
    public async Task ShutdownClosesActiveViewsAndReleasesThemThroughTheAdapter()
    {
        var adapter = new TestUIAdapter().Map<FirstView>();
        var host = await StartAsync(adapter);
        var ui = host.Context.Get<AUIPlugin>();
        var view = await ui.OpenAsync<FirstView>();
        await host.StopAsync();
        Assert.That(view!.CountOf("close"), Is.EqualTo(1));
        Assert.That(view.CountOf("destroy"), Is.EqualTo(1));
        Assert.That(adapter.ReleasedCount, Is.EqualTo(1));
    }

    /// <summary>View that closes itself from OnOpen, exercising the manager's reentrancy checks.</summary>
    public sealed class SelfClosingView : TestView
    {
        public static AUIPlugin? Ui;
        public bool CloseOnOpen;

        protected override void OnOpen(IUIData? data)
        {
            base.OnOpen(data);
            if (!CloseOnOpen)
                return;
            CloseOnOpen = false;
            Ui?.Close(this);
        }
    }

    [Test]
    public async Task OnOpenClosingItselfDoesNotActivateTheWindowAfterwards()
    {
        SelfClosingView.Ui = null;
        var adapter = new TestUIAdapter().Map<SelfClosingView>(_ => new SelfClosingView { CloseOnOpen = true });
        var host = await StartAsync(adapter);
        try
        {
            var ui = host.Context.Get<AUIPlugin>();
            SelfClosingView.Ui = ui;

            var view = await ui.OpenAsync<SelfClosingView>();

            Assert.That(view, Is.Not.Null);
            Assert.That(ui.TryGet<SelfClosingView>(out _), Is.False, "a view closed during OnOpen must not stay active");
            Assert.That(adapter.OpenedCount, Is.Zero, "the adapter must not activate a window that closed itself in OnOpen");
            Assert.That(adapter.ClosedCount, Is.EqualTo(1));
            Assert.That(view!.CountOf("open"), Is.EqualTo(1));
            Assert.That(view.CountOf("close"), Is.EqualTo(1));
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test]
    public async Task SingleReopenClosingItselfDuringOnOpenDoesNotThrowOrShowTheWindow()
    {
        SelfClosingView.Ui = null;
        var adapter = new TestUIAdapter().Map<SelfClosingView>();
        var host = await StartAsync(adapter);
        try
        {
            var ui = host.Context.Get<AUIPlugin>();
            SelfClosingView.Ui = ui;
            var view = await ui.OpenAsync<SelfClosingView>();
            Assert.That(view, Is.Not.Null);
            Assert.That(adapter.OpenedCount, Is.EqualTo(1));

            view!.CloseOnOpen = true;
            var reopened = await ui.OpenAsync<SelfClosingView>(EUIOpenMode.Single);

            Assert.That(reopened, Is.SameAs(view));
            Assert.That(ui.TryGet<SelfClosingView>(out _), Is.False);
            Assert.That(adapter.OpenedCount, Is.EqualTo(1), "the reopen must not call adapter.Open after OnOpen closed the window");
            Assert.That(adapter.ClosedCount, Is.EqualTo(1));
            Assert.That(view.CountOf("open"), Is.EqualTo(2));
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test]
    public async Task AdapterReturningADifferentViewTypeIsRejectedBeforeOpening()
    {
        // Simulates a broken registry/binding: the requested View type and the View created by the
        // adapter disagree. The manager must fail before showing a window with a mismatched View.
        var adapter = new TestUIAdapter().Map<FirstView>();
        adapter.OverrideViewFactory = _ => new SecondView();
        var host = await StartAsync(adapter);
        try
        {
            var ui = host.Context.Get<AUIPlugin>();

            await Assert.ThrowsAsync<InvalidOperationException>(async () => await ui.OpenAsync<FirstView>());

            Assert.That(adapter.OpenedCount, Is.Zero);
            Assert.That(adapter.ReleasedCount, Is.EqualTo(1), "the mismatched instance must be released");
            Assert.That(ui.TryGet<FirstView>(out _), Is.False);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test]
    public async Task ConcurrentPopsConsumeDistinctStackEntries()
    {
        var adapter = new TestUIAdapter().Map<FirstView>().Map<SecondView>();
        var host = await StartAsync(adapter);
        try
        {
            var ui = host.Context.Get<AUIPlugin>();
            var first = await ui.OpenAsync<FirstView>();
            ui.Push(first!);
            var second = await ui.OpenAsync<SecondView>();
            ui.Push(second!);

            var firstPop = ui.Pop<SecondView>();
            var secondPop = ui.Pop<SecondView>();

            Assert.That(await firstPop, Is.Not.Null);
            // The first pop consumed the SecondView entry atomically; the second one now sees the
            // FirstView on top and fails its requested type instead of reopening the same entry again.
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await secondPop);
            Assert.That(second!.CountOf("open"), Is.EqualTo(2), "the SecondView entry must be reopened exactly once");
        }
        finally
        {
            await host.StopAsync();
        }
    }
}
