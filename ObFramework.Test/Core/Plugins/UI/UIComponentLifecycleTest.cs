using ObFramework.Core;
using ObFramework.Plugins.UI;
using ObFramework.Plugins.UI.Controls;

namespace ObFramework.Test.Core.UI;

[TestFixture]
public class UIComponentLifecycleTest
{
    private sealed class Host : IUIWindow, IUIComponent, IUIAdapter
    {
        private readonly FirstView _view = new();
        public EUILevel Level => EUILevel.Common;
        public IArchitecture GetArchitecture() => Architecture;
        public IArchitecture Architecture { get; } = new CoreArchitectureTest.TestArchitecture();
        public UIComponentGroup Components { get; }
        public Host() => Components = new UIComponentGroup(this);
        public Task<UIViewInstance?> CreateAsync(Type viewType, CancellationToken ct = default)
            => Task.FromResult<UIViewInstance?>(new UIViewInstance(this, _view));
        public void Open(UIViewInstance instance, IUIData? data = null) { }
        public void Close(UIViewInstance instance) { }
        public void Release(UIViewInstance instance) => instance.View.Dispose();
        public bool TryGetView(IUIWindow window, out AUIView view)
        {
            view = _view;
            return this == window;
        }
    }

    private sealed class CurrencyBar : IGeneratedUIBinding, IUIComponent
    {
        private AUIView? _view;
        public IArchitecture GetArchitecture() => _view!.GetArchitecture();
        public UIComponentGroup Components { get; }
        public Action<AUIView>? OnAttach { get; init; }
        public CurrencyBar() => Components = new UIComponentGroup(this);
        public List<string> Calls { get; } = new();
        public void Attach(AUIView view)
        {
            _view = view;
            Calls.Add("attach");
            OnAttach?.Invoke(view);
        }
        public void RefreshBindings() => Calls.Add("refresh");
        public void SuspendBindings() => Calls.Add("suspend");
        public void Detach()
        {
            _view = null;
            Calls.Add("detach");
        }
    }

    private sealed class ReentrantView : TestView
    {
        public required UIComponentGroup Parent { get; init; }

        protected override void OnInit(IUIData? data)
        {
            base.OnInit(data);
            if (CountOf("init") == 1)
                Assert.Throws<InvalidOperationException>(() => Parent.AddOwned(new CurrencyBar(), this));
        }
    }

    [Test]
    public async Task InheritedChildCannotTakeOwnershipBeforeWindowInitialization()
    {
        var host = new Host();
        using var manager = new UIManager(host);
        var bar = new CurrencyBar
        {
            OnAttach = view => Assert.Throws<InvalidOperationException>(
                () => host.Components.AddOwned(new CurrencyBar(), view))
        };
        using var child = host.Components.AddInherited<FirstView>(bar, () => { });
        await manager.OpenAsync<FirstView>();
        Assert.That(bar.Calls, Is.EqualTo(new[] { "attach", "refresh" }));
    }

    [Test]
    public void OwnershipIsReservedBeforeInitAndRejectsDestroyedUninitializedViews()
    {
        using var group = new Host().Components;
        var view = new ReentrantView { Parent = group };
        using var child = group.AddOwned(new CurrencyBar(), view);
        Assert.That(view.Calls, Is.EqualTo(new[] { "init" }));
        var dead = new TestView();
        dead.Dispose();
        Assert.Throws<ObjectDisposedException>(() => group.AddOwned(new CurrencyBar(), dead));
    }

    [Test]
    public async Task CachedWindowPropagatesDisplayAndDestructionWithoutOpeningChildren()
    {
        var host = new Host();
        using var manager = new UIManager(host);
        var bar = new CurrencyBar();
        var view = new SecondView();
        var child = host.Components.AddOwned(bar, view);
        var external = new TestView();
        var nested = new CurrencyBar();
        bar.Components.AddBorrowed(nested, external);
        Assert.That(view.GetArchitecture(), Is.SameAs(host.Architecture));
        Assert.That(bar.Calls, Is.EqualTo(new[] { "attach" }));

        var window = await manager.OpenAsync<FirstView>();
        Assert.That(manager.TryGet<SecondView>(out _), Is.False);
        Assert.That(manager.Close(view), Is.False);
        child.Bind(new TestData("bag"));
        Assert.That(manager.Close(window), Is.True);
        var data = new TestData("shop");
        child.Bind(data);
        Assert.That(view.BoundData.Last(), Is.SameAs(data));
        Assert.That(await manager.OpenAsync<FirstView>(), Is.SameAs(window));
        await manager.StopAsync();

        Assert.That(view.Calls, Is.EqualTo(new[] { "init", "enabled", "bind", "disabled", "bind", "enabled", "disabled", "destroy" }));
        Assert.That(bar.Calls, Is.EqualTo(new[] { "attach", "refresh", "suspend", "refresh", "suspend", "detach" }));
        Assert.That(nested.Calls, Is.EqualTo(bar.Calls));
        external.Bind(data);
        Assert.That(external.Calls, Is.EqualTo(new[] { "bind" }));
        Assert.Throws<ObjectDisposedException>(() => child.Bind(data));
        using var next = new Host().Components;
        Assert.Throws<ObjectDisposedException>(() => next.AddBorrowed(new CurrencyBar(), view));
    }

    [Test]
    public void RemovingOneBorrowerLeavesOtherPresentationAndExternalViewAlive()
    {
        using var group = new Host().Components;
        using var view = new TestView();
        group.Resume();
        var bag = new CurrencyBar();
        var shop = new CurrencyBar();
        var handle = group.AddBorrowed(bag, view);
        group.AddBorrowed(shop, view);
        Assert.Throws<InvalidOperationException>(() => group.AddBorrowed(bag, view));
        handle.Dispose();
        handle.Dispose();
        group.Suspend();
        group.Resume();
        Assert.That(bag.Calls, Is.EqualTo(new[] { "attach", "refresh", "suspend", "detach" }));
        Assert.That(shop.Calls, Is.EqualTo(new[] { "attach", "refresh", "suspend", "refresh" }));
        Assert.That(view.Calls, Is.Empty);
    }
}
