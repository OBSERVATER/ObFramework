using System.Collections.Concurrent;
using ObFramework.Core;
using ObFramework.Plugins.UI;
using ObFramework.Plugins.UI.Controls;

namespace ObFramework.Test.Core.UI;

[TestFixture]
public sealed class UIComponentEventTest
{
    private sealed record ItemPayload(string Id, int Price) : IUIData;

    private sealed class SlotView : AUIView
    {
        public ItemPayload Current { get; private set; } = new("empty", 0);
        public event Action<ItemPayload>? Clicked;
        public event Action? Refreshed;

        protected override void OnBind(IUIData data) => Current = (ItemPayload)data;
        public void Click() => Clicked?.Invoke(Current);
        public void Refresh() => Refreshed?.Invoke();

        public Delegate? CaptureClicked() => Clicked;
    }

    private sealed class AltSlotView : AUIView { }

    private sealed class ParentView : AUIView
    {
        public List<string> Events { get; } = new();
    }

    private sealed class OtherParentView : AUIView { }

    private class SlotComponent : IGeneratedUIBinding
    {
        public SlotView? View { get; private set; }
        public int SubscribeCount;
        public int UnsubscribeCount;
        public void Attach(AUIView view) => View = view as SlotView;
        public void RefreshBindings() { }
        public void SuspendBindings() { }
        public void Detach() => View = null;
    }

    private sealed class NestedSlot : SlotComponent, IUIComponent
    {
        public NestedSlot() => Components = new UIComponentGroup(this);
        public UIComponentGroup Components { get; }
        public IArchitecture GetArchitecture() => throw new NotSupportedException();
    }

    private sealed class ParentHost : IController, IUIComponent, IUIComponentEventBinder
    {
        public IArchitecture GetArchitecture() => Architecture;
        public IArchitecture Architecture { get; } = new CoreArchitectureTest.TestArchitecture();
        public UIComponentGroup Components { get; }
        public SlotComponent? BoundSlot { get; set; }
        public int AutoBindCalls;

        public ParentHost() => Components = new UIComponentGroup(this);

        public void BindComponentEvents(IGeneratedUIBinding child, UIComponentBinding binding)
        {
            if (!ReferenceEquals(child, BoundSlot)) return;
            AutoBindCalls++;
            binding.OnViewEvent<SlotView, ParentView, ItemPayload>(
                (view, handler) =>
                {
                    BoundSlot!.SubscribeCount++;
                    view.Clicked += handler;
                    return () =>
                    {
                        BoundSlot.UnsubscribeCount++;
                        view.Clicked -= handler;
                    };
                },
                (parent, item) => parent.Events.Add($"{item.Id}:{item.Price}"));
        }
    }

    private sealed class WindowAdapter : IUIAdapter
    {
        public readonly ParentHost Window = new();
        public readonly ParentView View = new();
        public readonly SlotComponent Slot = new();
        public readonly SlotView SlotView = new();

        public WindowAdapter()
        {
            Window.BoundSlot = Slot;
            Window.Components.AddOwned(Slot, SlotView);
        }

        public Task<UIViewInstance?> CreateAsync(Type viewType, CancellationToken ct = default)
            => Task.FromResult<UIViewInstance?>(new UIViewInstance(new WindowProxy(Window), View));

        public void Open(UIViewInstance instance, IUIData? data = null) { }
        public void Close(UIViewInstance instance) { }
        public void Release(UIViewInstance instance) => instance.View.Dispose();
        public bool TryGetView(IUIWindow window, out AUIView view) { view = View; return true; }

        private sealed class WindowProxy : IUIWindow, IUIComponent
        {
            private readonly ParentHost _host;
            public WindowProxy(ParentHost host) => _host = host;
            public EUILevel Level => EUILevel.Common;
            public UIComponentGroup Components => _host.Components;
            public IArchitecture GetArchitecture() => _host.GetArchitecture();
        }
    }

    [Test]
    public void TwoParentsStayIsolatedAcrossReopenAndRebind()
    {
        var bagHost = new ParentHost();
        var shopHost = new ParentHost();
        using var bagView = new ParentView();
        using var shopView = new ParentView();
        var bagSlot = new SlotComponent();
        var shopSlot = new SlotComponent();
        bagHost.BoundSlot = bagSlot;
        shopHost.BoundSlot = shopSlot;
        bagHost.Components.SetContext(bagView);
        shopHost.Components.SetContext(shopView);

        using var bagSlotView = new SlotView();
        using var shopSlotView = new SlotView();
        var bagHandle = bagHost.Components.AddBorrowed(bagSlot, bagSlotView);
        var shopHandle = shopHost.Components.AddBorrowed(shopSlot, shopSlotView);
        bagHandle.Bind(new ItemPayload("potion", 10));
        shopHandle.Bind(new ItemPayload("sword", 50));

        // Events do not subscribe before Resume.
        bagSlotView.Click();
        shopSlotView.Click();
        Assert.That(bagView.Events, Is.Empty);
        Assert.That(shopView.Events, Is.Empty);
        Assert.That(bagSlot.SubscribeCount, Is.Zero);

        bagHost.Components.Resume();
        bagHost.Components.Resume(); // Idempotent.
        shopHost.Components.Resume();
        bagSlotView.Click();
        shopSlotView.Click();
        Assert.That(bagView.Events, Is.EqualTo(new[] { "potion:10" }));
        Assert.That(shopView.Events, Is.EqualTo(new[] { "sword:50" }));

        // A copied invocation list from the old item cannot dispatch after reuse.
        var stale = (Action<ItemPayload>)bagSlotView.CaptureClicked()!;
        var oldItem = bagSlotView.Current;
        bagHandle.Bind(new ItemPayload("elixir", 99));
        stale(oldItem);
        bagSlotView.Click();
        Assert.That(bagView.Events, Is.EqualTo(new[] { "potion:10", "elixir:99" }));
        Assert.That(shopView.Events, Is.EqualTo(new[] { "sword:50" }));

        // Repeated close/reopen on bag while shop remains open keeps exactly one subscription each.
        for (int i = 0; i < 3; i++)
        {
            bagHost.Components.Suspend();
            bagHost.Components.Suspend(); // Idempotent.
            bagSlotView.Click();
            bagHost.Components.Resume();
        }
        bagSlotView.Click();
        shopSlotView.Click();
        Assert.That(bagView.Events, Is.EqualTo(new[] { "potion:10", "elixir:99", "elixir:99" }));
        Assert.That(shopView.Events, Is.EqualTo(new[] { "sword:50", "sword:50" }));
        Assert.That(bagSlot.SubscribeCount, Is.EqualTo(5));
        Assert.That(bagSlot.UnsubscribeCount, Is.EqualTo(4));

        // Disposing one parent leaves the other unaffected.
        bagHost.Components.Dispose();
        bagSlotView.Click();
        shopSlotView.Click();
        Assert.That(bagView.Events, Has.Count.EqualTo(3));
        Assert.That(shopView.Events, Is.EqualTo(new[] { "sword:50", "sword:50", "sword:50" }));
        Assert.That(bagSlot.UnsubscribeCount, Is.EqualTo(5));
        Assert.That(bagHost.AutoBindCalls, Is.EqualTo(1));
        Assert.That(shopHost.AutoBindCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task UIManagerDrivesEventSubscriptionsAcrossOpenCloseReopenAndStop()
    {
        var adapter = new WindowAdapter();
        using var manager = new UIManager(adapter);
        adapter.SlotView.Bind(new ItemPayload("scroll", 15));

        var view = (ParentView)(await manager.OpenAsync<ParentView>())!;
        adapter.SlotView.Click();
        Assert.That(view.Events, Is.EqualTo(new[] { "scroll:15" }));

        Assert.That(manager.Close(view), Is.True);
        adapter.SlotView.Bind(new ItemPayload("ring", 80));
        adapter.SlotView.Click();
        Assert.That(view.Events, Is.EqualTo(new[] { "scroll:15" }));

        await manager.OpenAsync<ParentView>();
        adapter.SlotView.Click();
        Assert.That(view.Events, Is.EqualTo(new[] { "scroll:15", "ring:80" }));
        Assert.That(adapter.Slot.SubscribeCount, Is.EqualTo(2));
        Assert.That(adapter.Slot.UnsubscribeCount, Is.EqualTo(1));

        await manager.StopAsync();
        adapter.SlotView.Click();
        Assert.That(view.Events, Is.EqualTo(new[] { "scroll:15", "ring:80" }));
        Assert.That(adapter.Slot.UnsubscribeCount, Is.EqualTo(2));
    }

    [Test]
    public void SharedChildViewUnsubscribesOnlyTheSuspendedParentAndDropsCopiedDelegates()
    {
        var firstHost = new ParentHost();
        var secondHost = new ParentHost();
        using var firstParent = new ParentView();
        using var secondParent = new ParentView();
        using var sharedChild = new SlotView();
        var firstSlot = new SlotComponent();
        var secondSlot = new SlotComponent();
        firstHost.BoundSlot = firstSlot;
        secondHost.BoundSlot = secondSlot;
        firstHost.Components.SetContext(firstParent);
        secondHost.Components.SetContext(secondParent);
        firstHost.Components.AddBorrowed(firstSlot, sharedChild).Bind(new ItemPayload("gem", 5));
        secondHost.Components.AddBorrowed(secondSlot, sharedChild);
        firstHost.Components.Resume();
        secondHost.Components.Resume();

        var staleCopy = (Action<ItemPayload>)sharedChild.CaptureClicked()!;
        sharedChild.Bind(new ItemPayload("ring", 7));
        staleCopy.Invoke(new ItemPayload("gem", 5));
        Assert.That(firstParent.Events, Is.Empty);
        Assert.That(secondParent.Events, Is.Empty);
        staleCopy = (Action<ItemPayload>)sharedChild.CaptureClicked()!;
        firstHost.Components.Suspend();
        staleCopy.Invoke(new ItemPayload("stale", 1));
        Assert.That(firstParent.Events, Is.Empty);
        Assert.That(secondParent.Events, Is.EqualTo(new[] { "stale:1" }));

        sharedChild.Click();
        Assert.That(firstParent.Events, Is.Empty);
        Assert.That(secondParent.Events, Is.EqualTo(new[] { "stale:1", "ring:7" }));

        firstHost.Components.Dispose();
        secondHost.Components.Dispose();
    }

    [Test]
    public void ContextSwitchFollowsInheritedBorrowedAndNestedChildrenWithoutStaleEvents()
    {
        using var first = new SlotView();
        using var second = new SlotView();
        first.Bind(new ItemPayload("a", 1));
        second.Bind(new ItemPayload("b", 2));
        var log = new List<string>();
        using var group = new UIComponentGroup(first);
        group.SetContext(first);
        var inherited = new SlotComponent();
        group.AddInherited<SlotView>(inherited, () => { })
            .OnViewEvent<SlotView, SlotView, ItemPayload>(
                static (v, h) => { v.Clicked += h; return () => v.Clicked -= h; },
                (parent, item) => log.Add($"{parent.Current.Id}->{item.Id}"));
        group.Resume();

        first.Click();
        // Incompatible switch preserves existing subscription.
        using var wrong = new OtherParentView();
        Assert.Throws<ArgumentException>(() => group.SetContext(wrong));
        first.Click();

        group.SetContext(second);
        first.Click();
        second.Click();
        group.SetContext(null);
        second.Click();
        group.SetContext(first);
        first.Click();
        Assert.That(log, Is.EqualTo(new[] { "a->a", "a->a", "b->b", "a->a" }));

        // Independent child re-targets the new parent View on SetContext and stops when context is null.
        using var childView = new SlotView();
        childView.Bind(new ItemPayload("item", 7));
        using var p1 = new ParentView();
        using var p2 = new ParentView();
        using var parentGroup = new UIComponentGroup(p1);
        parentGroup.SetContext(p1);
        parentGroup.AddBorrowed(new SlotComponent(), childView)
            .OnViewEvent<SlotView, ParentView>(
                static (v, h) => { v.Refreshed += h; return () => v.Refreshed -= h; },
                parent => parent.Events.Add("refresh"));
        parentGroup.Resume();
        childView.Refresh();
        parentGroup.SetContext(null);
        childView.Refresh();
        parentGroup.SetContext(p2);
        childView.Refresh();
        Assert.That(p1.Events, Is.EqualTo(new[] { "refresh" }));
        Assert.That(p2.Events, Is.EqualTo(new[] { "refresh" }));
    }

    [Test]
    public void InvalidTypesNullArgumentsAndRollbackStayConsistent()
    {
        var host = new ParentHost();
        using var validParent = new ParentView();
        using var wrongParent = new OtherParentView();
        using var slotView = new SlotView();
        using var wrongChild = new AltSlotView();
        var slot = new SlotComponent();
        host.BoundSlot = slot;

        // Wrong parent context rejected before attaching or modifying ownership.
        host.Components.SetContext(wrongParent);
        Assert.Throws<ArgumentException>(() => host.Components.AddOwned(slot, slotView));
        Assert.That(slotView.IsInitialized, Is.False);

        // Wrong child view rejected before claiming ownership.
        host.Components.SetContext(validParent);
        Assert.Throws<ArgumentException>(() => host.Components.AddOwned(slot, wrongChild));
        Assert.That(wrongChild.IsInitialized, Is.False);

        // Switching parent context to incompatible type leaves existing subscription intact.
        var handle = host.Components.AddOwned(slot, slotView);
        host.Components.Resume();
        Assert.Throws<ArgumentException>(() => host.Components.SetContext(wrongParent));
        slotView.Bind(new ItemPayload("ok", 3));
        slotView.Click();
        Assert.That(validParent.Events, Is.EqualTo(new[] { "ok:3" }));

        // Parameter/null checks and rollback on null unsubscribe.
        Assert.Throws<ArgumentNullException>(() => handle.OnViewEvent<SlotView, ParentView>(null!, _ => { }));
        Assert.Throws<ArgumentNullException>(() => handle.OnViewEvent<SlotView, ParentView>(static (v, h) => () => { }, null!));
        Assert.Throws<InvalidOperationException>(() => handle.OnViewEvent<SlotView, ParentView>(static (v, h) => null!, _ => { }));

        // Hot addition while active subscribes immediately; throwing during Start rolls back.
        int hotUnsubscribed = 0;
        handle.OnViewEvent<SlotView, ParentView>(
            (v, h) => { v.Refreshed += h; return () => { hotUnsubscribed++; v.Refreshed -= h; }; },
            p => p.Events.Add("hot"));
        slotView.Refresh();
        Assert.That(validParent.Events, Is.EqualTo(new[] { "ok:3", "hot" }));
        Assert.Throws<InvalidOperationException>(() =>
            handle.OnViewEvent<SlotView, ParentView>(static (v, h) => throw new InvalidOperationException("boom"), _ => { }));

        // Reentrant Stop inside Subscribe unsubscribes immediately without leaking.
        int unsubscribed = 0;
        using var group = new UIComponentGroup(validParent);
        group.SetContext(validParent);
        group.AddBorrowed(new SlotComponent(), slotView).OnViewEvent<SlotView, ParentView>(
            (v, h) =>
            {
                group.Suspend();
                v.Refreshed += h;
                return () => { unsubscribed++; v.Refreshed -= h; };
            },
            p => p.Events.Add("reentrant"));
        group.Resume();
        slotView.Refresh();
        Assert.That(unsubscribed, Is.EqualTo(1));
        // The earlier live "hot" subscription still fires; the reentrant one was immediately unsubscribed.
        Assert.That(validParent.Events, Is.EqualTo(new[] { "ok:3", "hot", "hot" }));

        handle.Dispose();
        Assert.That(hotUnsubscribed, Is.EqualTo(1));
        Assert.Throws<ObjectDisposedException>(() => handle.OnViewEvent<SlotView, ParentView>(static (v, h) => () => { }, _ => { }));
        host.Components.Dispose();
    }

    [Test]
    public void RebindingCannotResubscribeAfterAnUnsubscribeCallbackSuspendsTheGroup()
    {
        using var parent = new ParentView();
        using var child = new SlotView();
        using var group = new UIComponentGroup(parent);
        group.SetContext(parent);
        group.AddBorrowed(new SlotComponent(), child)
            .OnViewEvent<SlotView, ParentView, ItemPayload>(
                (v, h) =>
                {
                    v.Clicked += h;
                    return () => { v.Clicked -= h; v.Refresh(); group.Suspend(); };
                },
                (p, item) => p.Events.Add(item.Id))
            .OnViewEvent<SlotView, ParentView>(
                static (v, h) => { v.Refreshed += h; return () => v.Refreshed -= h; },
                p => p.Events.Add("stale"));
        group.Resume();
        child.Bind(new ItemPayload("new", 1));
        Assert.That(child.CaptureClicked(), Is.Null);
        Assert.That(parent.Events, Is.Empty);
    }

    [Test]
    public void StartRollbackStopIsolationAndParameterThrowStillUnsubscribeEvents()
    {
        using var parent = new ParentView();
        using var child = new SlotView();

        // StartEvents rolls back earlier subscriptions when a later Subscribe throws.
        int firstUnsub = 0;
        using (var group = new UIComponentGroup(parent))
        {
            group.SetContext(parent);
            group.AddBorrowed(new SlotComponent(), child)
                .OnViewEvent<SlotView, ParentView>(
                    (v, h) => { v.Refreshed += h; return () => { firstUnsub++; v.Refreshed -= h; }; },
                    p => p.Events.Add("first"))
                .OnViewEvent<SlotView, ParentView>(
                    static (v, h) => throw new InvalidOperationException("second failed"),
                    p => p.Events.Add("second"));
            Assert.Throws<InvalidOperationException>(group.Resume);
            Assert.That(firstUnsub, Is.EqualTo(1));
            child.Refresh();
            Assert.That(parent.Events, Is.Empty);
        }

        // StopEvents isolates an exception in one unsubscribe so remaining events still stop.
        int secondUnsub = 0;
        using (var group = new UIComponentGroup(parent))
        {
            group.SetContext(parent);
            var slot = new NestedSlot();
            using var nestedView = new SlotView();
            slot.Components.AddBorrowed(new SlotComponent(), nestedView)
                .OnViewEvent<SlotView, SlotView>(
                    static (v, h) => { v.Refreshed += h; return () => v.Refreshed -= h; },
                    _ => parent.Events.Add("nested"));
            group.AddBorrowed(slot, child)
                .OnViewEvent<SlotView, ParentView>(
                    (v, h) => { v.Refreshed += h; return () => { secondUnsub++; v.Refreshed -= h; }; },
                    p => p.Events.Add("surviving"))
                .OnViewEvent<SlotView, ParentView>(
                    static (v, h) => { v.Refreshed += h; return () => { v.Refreshed -= h; v.Refresh(); throw new InvalidOperationException("unsub failed"); }; },
                    p => p.Events.Add("throwing"));
            group.Resume();
            var error = Assert.Throws<AggregateException>(group.Suspend);
            Assert.That(error!.InnerExceptions, Has.Count.EqualTo(1));
            Assert.That(error.InnerExceptions[0], Is.TypeOf<InvalidOperationException>().With.Message.EqualTo("unsub failed"));
            Assert.That(secondUnsub, Is.EqualTo(1));
            nestedView.Refresh();
            child.Refresh();
            Assert.That(parent.Events, Is.Empty);
        }

        // DisconnectContext still stops events even when a parameter unsubscribe throws.
        int unsubAfterParamThrow = 0;
        using (var group = new UIComponentGroup(parent))
        using (var nextParent = new ParentView())
        {
            var prop = new ThrowingUnbindProperty(1);
            group.SetContext(parent);
            group.AddBorrowed(new SlotComponent(), child)
                .From<ParentView, int>(_ => prop, _ => { })
                .OnViewEvent<SlotView, ParentView>(
                    (v, h) => { v.Refreshed += h; return () => { unsubAfterParamThrow++; v.Refreshed -= h; }; },
                    p => p.Events.Add("stopped"));
            group.Resume();
            prop.OnUnbind = child.Refresh;
            prop.ThrowOnUnbind = true;
            Assert.Throws<InvalidOperationException>(() => group.SetContext(nextParent));
            Assert.That(unsubAfterParamThrow, Is.EqualTo(1));
            child.Refresh();
            Assert.That(parent.Events, Is.Empty);
            Assert.That(nextParent.Events, Is.Empty);
        }

        // Reentrant Suspend + Resume on the same context/view inside StartEvents stops the outer loop cleanly.
        int firstReentrySub = 0;
        int secondSub = 0;
        using (var group = new UIComponentGroup(parent))
        {
            bool bounced = false;
            group.SetContext(parent);
            group.AddBorrowed(new SlotComponent(), child)
                .OnViewEvent<SlotView, ParentView>(
                    (v, h) =>
                    {
                        firstReentrySub++;
                        if (!bounced)
                        {
                            bounced = true;
                            group.Suspend();
                            group.Resume();
                        }
                        v.Refreshed += h;
                        return () => v.Refreshed -= h;
                    },
                    p => p.Events.Add("first-reentry"))
                .OnViewEvent<SlotView, ParentView>(
                    (v, h) =>
                    {
                        secondSub++;
                        v.Refreshed += h;
                        return () => v.Refreshed -= h;
                    },
                    p => p.Events.Add("second-reentry"));
            group.Resume();
            Assert.That(firstReentrySub, Is.EqualTo(2));
            Assert.That(secondSub, Is.EqualTo(1));
            child.Refresh();
            Assert.That(parent.Events, Is.EqualTo(new[] { "first-reentry", "second-reentry" }));
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DestroyedBorrowedViewsCannotDispatch(bool destroyParent)
    {
        using var parent = new ParentView();
        using var child = new SlotView();
        using var group = new UIComponentGroup(parent);
        group.SetContext(parent);
        group.AddBorrowed(new SlotComponent(), child)
            .OnViewEvent<SlotView, ParentView>(
                static (v, h) => { v.Refreshed += h; return () => v.Refreshed -= h; },
                p => p.Events.Add("refresh"));
        group.Resume();
        if (destroyParent) parent.Dispose();
        else child.Dispose();
        child.Refresh();
        Assert.That(parent.Events, Is.Empty);
    }

    [Test]
    public void SuspensionBlocksSiblingEventsBeforeAnyUnsubscribeRuns()
    {
        using var parent = new ParentView();
        using var first = new SlotView();
        using var second = new SlotView();
        using var group = new UIComponentGroup(parent);
        group.SetContext(parent);
        group.AddBorrowed(new SlotComponent(), first)
            .OnViewEvent<SlotView, ParentView>(
                static (v, h) => { v.Refreshed += h; return () => v.Refreshed -= h; },
                p => p.Events.Add("first"));
        group.AddBorrowed(new SlotComponent(), second)
            .OnViewEvent<SlotView, ParentView>((_, _) => first.Refresh, _ => { });
        group.Resume();
        group.Suspend();
        Assert.That(parent.Events, Is.Empty);
    }

    private sealed class ThrowingUnbindProperty : IReadonlyBindableProperty<int>
    {
        private Action<int>? _listeners;
        public Action? OnUnbind;
        public bool ThrowOnUnbind;
        public int Value { get; }
        public ThrowingUnbindProperty(int value) => Value = value;
        public void Bind(Action<int> onEvent, bool trigger = false)
        {
            if (trigger) onEvent(Value);
            _listeners += onEvent;
        }
        public void UnBind(Action<int> onEvent)
        {
            _listeners -= onEvent;
            OnUnbind?.Invoke();
            if (ThrowOnUnbind) throw new InvalidOperationException("param unbind failed");
        }
    }

    [Test]
    public void BackgroundEventMarshalsBothAritiesAndDropsAcrossSuspendResumeAndDispose()
    {
        var queue = new ConcurrentQueue<Action>();
        var mainId = Environment.CurrentManagedThreadId;
        UIBindingDispatch.ConfigureMainThread(mainId, queue.Enqueue);
        try
        {
            using var parent = new ParentView();
            using var child = new SlotView();
            child.Bind(new ItemPayload("bg", 42));
            using var group = new UIComponentGroup(parent);
            group.SetContext(parent);
            int handlerThread = -1;
            var binding = group.AddBorrowed(new SlotComponent(), child)
                .OnViewEvent<SlotView, ParentView, ItemPayload>(
                    static (v, h) => { v.Clicked += h; return () => v.Clicked -= h; },
                    (p, item) => { handlerThread = Environment.CurrentManagedThreadId; p.Events.Add(item.Id); })
                .OnViewEvent<SlotView, ParentView>(
                    static (v, h) => { v.Refreshed += h; return () => v.Refreshed -= h; },
                    p => { handlerThread = Environment.CurrentManagedThreadId; p.Events.Add("ping"); });
            group.Resume();

            Task.Run(child.Click).GetAwaiter().GetResult();
            Task.Run(child.Refresh).GetAwaiter().GetResult();
            Assert.That(parent.Events, Is.Empty);
            Assert.That(queue.Count, Is.EqualTo(2));
            while (queue.TryDequeue(out var action))
            {
                action();
                Assert.That(handlerThread, Is.EqualTo(mainId));
            }
            Assert.That(parent.Events, Is.EqualTo(new[] { "bg", "ping" }));

            Task.Run(child.Click).GetAwaiter().GetResult();
            Task.Run(child.Refresh).GetAwaiter().GetResult();
            binding.Bind(new ItemPayload("next", 43));
            while (queue.TryDequeue(out var afterChildBind)) afterChildBind();
            Assert.That(parent.Events, Is.EqualTo(new[] { "bg", "ping" }));

            Task.Run(child.Click).GetAwaiter().GetResult();
            parent.Bind(new ItemPayload("other", 44));
            Task.Run(child.Click).GetAwaiter().GetResult();
            while (queue.TryDequeue(out var afterBind)) afterBind();
            Assert.That(parent.Events, Is.EqualTo(new[] { "bg", "ping", "next" }));

            Task.Run(child.Click).GetAwaiter().GetResult();
            child.Bind(new ItemPayload("direct", 45));
            while (queue.TryDequeue(out var afterDirectBind)) afterDirectBind();
            Assert.That(parent.Events, Is.EqualTo(new[] { "bg", "ping", "next" }));

            UIBindingDispatch.ConfigureMainThread(mainId, callback => callback());
            Task.Run(child.Click).GetAwaiter().GetResult();
            Task.Run(child.Refresh).GetAwaiter().GetResult();
            Assert.That(parent.Events, Is.EqualTo(new[] { "bg", "ping", "next" }));
            UIBindingDispatch.ConfigureMainThread(mainId, queue.Enqueue);

            // A queued callback cannot cross a suspend/resume cycle.
            Task.Run(child.Click).GetAwaiter().GetResult();
            group.Suspend();
            group.Resume();
            Assert.That(queue.TryDequeue(out var staleAfterReopen), Is.True);
            staleAfterReopen!();
            Assert.That(parent.Events, Is.EqualTo(new[] { "bg", "ping", "next" }));

            // Queued then Dispose -> dropped.
            Task.Run(child.Refresh).GetAwaiter().GetResult();
            group.Dispose();
            Assert.That(queue.TryDequeue(out var staleAfterDispose), Is.True);
            staleAfterDispose!();
            Assert.That(parent.Events, Is.EqualTo(new[] { "bg", "ping", "next" }));
        }
        finally
        {
            UIBindingDispatch.ConfigureMainThread(-1, null);
        }
    }
}
