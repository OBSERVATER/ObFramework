using ObFramework.Core;
using ObFramework.Plugins.UI;
using ObFramework.Plugins.UI.Controls;

namespace ObFramework.Test.Core.UI;

[TestFixture]
public class UIComponentParameterTest
{
    private class Stats : AUIView
    {
        public BindableProperty<int>? Health { get; set; } = new(1);
    }

    private class Label : IGeneratedUIBinding
    {
        private Stats? _view;
        public int Display { get; private set; }
        public void Attach(AUIView view) => _view = (Stats)view;
        public void RefreshBindings() => Display = _view!.Health!.Value;
        public void SuspendBindings() { }
        public void Detach() => _view = null;
        public void Clear() => Display = 0;
    }

    private sealed class PlayerStats : Stats { }

    private sealed class Panel : Label, IUIComponent
    {
        public UIComponentGroup Components { get; }
        public Panel() => Components = new UIComponentGroup(this);
        public IArchitecture GetArchitecture() => null!;
    }

    [TestCase(true)]
    [TestCase(false)]
    public void NestedTypeMismatchPreservesSiblingAndNestedSubscriptions(bool inherited)
    {
        using var player = new PlayerStats();
        using var other = new Stats();
        using var group = new UIComponentGroup(player);
        group.SetContext(player);
        var siblingValues = new List<int>();
        group.AddBorrowed(new Label(), player).From<Stats, int>(v => v.Health!, siblingValues.Add);
        var panel = new Panel();
        group.AddInherited<Stats>(panel, panel.Clear);
        var nested = new Label();
        var values = new List<int>();
        if (inherited)
            panel.Components.AddInherited<PlayerStats>(nested, nested.Clear)
                .From<Stats, int>(v => v.Health!, values.Add);
        else
            panel.Components.AddBorrowed(nested, player)
                .From<PlayerStats, int>(v => v.Health!, values.Add);
        group.Resume();

        Assert.Throws<ArgumentException>(() => group.SetContext(other));
        player.Health!.Value = 2;
        Assert.That(siblingValues, Is.EqualTo(new[] { 1, 2 }));
        Assert.That(values, Is.EqualTo(new[] { 1, 2 }));
    }

    [Test]
    public void InvalidContextIsRejectedAndAMissingSourceCanBeRepairedBeforeResume()
    {
        using var first = new Stats();
        using var second = new Stats { Health = null };
        using var group = new UIComponentGroup(first);
        group.SetContext(first);
        var values = new List<int>();
        var sibling = new Label();
        group.AddBorrowed(new Label(), first).From<Stats, int>(s => s.Health!, values.Add);
        group.AddInherited<Stats>(sibling, sibling.Clear);
        group.Resume();

        using var wrong = new FirstView();
        Assert.Throws<ArgumentException>(() => group.SetContext(wrong));
        first.Health!.Value = 2;
        Assert.That(values, Is.EqualTo(new[] { 1, 2 }));

        Assert.Throws<InvalidOperationException>(() => group.SetContext(second));
        first.Health.Value = 3;
        second.Health = new BindableProperty<int>(4);
        group.Resume();
        Assert.That(values, Is.EqualTo(new[] { 1, 2, 4 }));
        Assert.That(sibling.Display, Is.EqualTo(4));
    }

    [Test]
    public void SwitchingWithinPublisherInvocationIgnoresTheCopiedOldHandler()
    {
        using var first = new Stats();
        using var second = new Stats { Health = new BindableProperty<int>(8) };
        using var group = new UIComponentGroup(first);
        group.SetContext(first);
        first.Health!.Bind(_ => group.SetContext(second));
        var values = new List<int>();
        group.AddBorrowed(new Label(), first).From<Stats, int>(s => s.Health!, values.Add);
        group.Resume();
        first.Health.Value = 3;
        second.Health!.Value = 9;
        group.Dispose();
        second.Health.Value = 10;
        Assert.That(values, Is.EqualTo(new[] { 1, 8, 9 }));
    }
}
