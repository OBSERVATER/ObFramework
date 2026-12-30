using ObFramework.Plugins.UI;

namespace ObFramework.Test.Core.UI;

[TestFixture]
public class UIViewAllocationTest
{
    private sealed class EmptyView : AUIView { }

    private sealed class ActionView : AUIView
    {
        public sealed class ActionCommand : AUICommand
        {
            public ActionCommand(ActionView view) : base(view, nameof(ActionCommand)) { }
            protected override void ExecuteCore() { }
        }

        public readonly ActionCommand Command;
        public ActionView() => Command = new ActionCommand(this);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MeasureCreationAndNormalClose(bool execute)
    {
        Measure(execute, 1024);
        var (create, close) = Measure(execute, 10000);
        TestContext.Out.WriteLine($".NET {Environment.Version}, execute={execute}, warmup=1024, n=10000, create={create / 10000.0} B/view, close={close / 10000.0} B/view");
        Assert.That(close, Is.Zero);
    }

    private static (long Create, long Close) Measure(bool execute, int count)
    {
        var views = new AUIView[count];
        var start = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < count; i++)
            views[i] = execute ? new ActionView() : new EmptyView();
        var created = GC.GetAllocatedBytesForCurrentThread();
        foreach (var view in views)
        {
            view.OpenView(null);
            if (view is ActionView action)
                action.Command.Execute();
        }
        var opened = GC.GetAllocatedBytesForCurrentThread();
        foreach (var view in views)
            view.CloseView();
        return (created - start, GC.GetAllocatedBytesForCurrentThread() - opened);
    }
}
