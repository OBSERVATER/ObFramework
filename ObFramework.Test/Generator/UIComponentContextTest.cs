namespace ObFramework.Test.Generator;

[TestFixture]
public class UIComponentContextTest
{
    [Test]
    public void SiblingParametersAndInheritedSubtreeFollowOnlyTheCurrentContext()
    {
        var sample = UnityBindingTestHarness.Compile("""
            using System;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Adapter.Unity.ViewBinding;
            using ObFramework.Plugins.UI;

            public interface IBar { }
            public partial class Stats : AUIView
            {
                public BindableProperty<float> Health { get; } = new BindableProperty<float>();
                public BindableProperty<float> Mana { get; } = new BindableProperty<float>();
                public string Title { get; private set; }
                public void Rename(string text) { Title = text; NotifyPropertyChanged(nameof(Title)); }
            }

            [BindView(typeof(Stats), typeof(IBar))]
            public partial class Bar : UnityEngine.MonoBehaviour, IBar, IUIComponent
            {
                public UIComponentGroup Components { get; }
                public Bar() => Components = new UIComponentGroup(this);
                public IArchitecture GetArchitecture() => null;
                [UIBindData(nameof(Stats.Health))]
                public UnityEngine.UI.Slider Gauge = new UnityEngine.UI.Slider();
                public void Clear() => Gauge.value = 0;

                public static void Run()
                {
                    using var first = new Stats();
                    using var second = new Stats();
                    first.Health.Value = 12;
                    first.Mana.Value = 32;
                    second.Health.Value = 75;
                    second.Mana.Value = 45;
                    first.Rename("first");
                    second.Rename("second");

                    using var parent = new Bar().Components;
                    var hp = new Bar();
                    var mp = new Bar();
                    var inherited = new Bar();
                    var nested = new Bar();
                    using var hpView = new Stats();
                    using var mpView = new Stats();
                    string name = null;
                    int writes = 0;
                    parent.AddBorrowed(hp, hpView)
                        .Constant("HP", hpView.Rename)
                        .From<Stats, float>(v => v.Health, value => { writes++; hpView.Health.Value = value; });
                    parent.AddBorrowed(mp, mpView)
                        .Observe<Stats, string>(v => v.Title, value => name = value)
                        .From<Stats, float>(v => v.Mana, value => mpView.Health.Value = value);
                    parent.AddInherited<Stats>(inherited, inherited.Clear);
                    inherited.Components.AddInherited<Stats>(nested, nested.Clear);
                    parent.SetContext(first);
                    if (writes != 0) throw new Exception("applied before resume");
                    parent.Resume();
                    if (writes != 1 || hpView.Title != "HP" || name != "first" ||
                        hp.Gauge.value != 12 || mp.Gauge.value != 32 || nested.Gauge.value != 12)
                        throw new Exception("first display");
                    first.Mana.Value = 8;
                    first.Rename("renamed");
                    if (name != "renamed" || mp.Gauge.value != 8 || writes != 1)
                        throw new Exception("siblings leaked");

                    // Applying HP during a switch must not publish stale Mana or inherited Health,
                    // even if the setter changes the outgoing parent while its siblings are waiting.
                    int stale = 0;
                    void Track(float value) { if (value == -1) stale++; }
                    mp.Gauge.onValueChanged.AddListener(Track);
                    inherited.Gauge.onValueChanged.AddListener(Track);
                    nested.Gauge.onValueChanged.AddListener(Track);
                    hp.Gauge.onValueChanged.AddListener(value =>
                    {
                        if (value != 75 && value != 0) return;
                        first.Mana.Value = -1;
                        first.Health.Value = -1;
                    });
                    parent.SetContext(second);
                    if (stale != 0) throw new Exception("old siblings observed context replacement");
                    first.Health.Value = 99;
                    first.Rename("old");
                    if (writes != 2 || hp.Gauge.value != 75 || mp.Gauge.value != 45 ||
                        inherited.Gauge.value != 75 || nested.Gauge.value != 75 || name != "second")
                        throw new Exception("old subscription or stale value");

                    parent.Suspend();
                    first.Mana.Value = 22;
                    parent.SetContext(first);
                    first.Health.Value = 10;
                    if (writes != 2 || nested.Gauge.value != 75) throw new Exception("hidden update");
                    parent.Resume();
                    if (writes != 3 || hp.Gauge.value != 10 || nested.Gauge.value != 10)
                        throw new Exception("resume");
                    parent.SetContext(null);
                    if (stale != 0) throw new Exception("old siblings observed context removal");
                    first.Health.Value = 4;
                    if (writes != 4 || name != null || hpView.Title != "HP" || hp.Gauge.value != 0 ||
                        mp.Gauge.value != 0 || inherited.Gauge.value != 0 || nested.Gauge.value != 0)
                        throw new Exception("clear");
                    parent.SetContext(second);
                    second.Health.Value = 2;
                    if (writes != 6 || hp.Gauge.value != 2 || nested.Gauge.value != 2)
                        throw new Exception("recovery");
                }
            }
            """);
        UnityBindingTestHarness.RunExercise(sample, "Bar");
    }
}
