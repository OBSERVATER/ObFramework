namespace ObFramework.Test.Generator;

[TestFixture]
public class UIComponentBindingTest
{
    [Test]
    public void ParentSuspensionSurvivesNativeEnableAndRebinding()
    {
        var sample = UnityBindingTestHarness.Compile("""
            using System;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Adapter.Unity.ViewBinding;
            using ObFramework.Plugins.UI;

            public interface IBar { }
            public sealed class Item : IUIData { public string Name; }
            public partial class BarView : AUIView
            {
                public BindableProperty<string> Title { get; } = new BindableProperty<string>("initial");
                public BindableProperty<bool> Editable { get; } = new BindableProperty<bool>(true);
                protected override void OnBind(IUIData data) => Title.Value = ((Item)data).Name;
            }

            [BindView(typeof(BarView), typeof(IBar))]
            public partial class Bar : UnityEngine.MonoBehaviour, IBar, IUIComponent
            {
                public UIComponentGroup Components { get; }
                public Bar() => Components = new UIComponentGroup(this);
                public IArchitecture GetArchitecture() => null;

                [UIBindData(nameof(BarView.Title), Mode = UIBindMode.TwoWay)]
                [UIBindData(nameof(BarView.Editable), Target = "interactable")]
                public UnityEngine.UI.InputField Input = new UnityEngine.UI.InputField();

                public static void Run()
                {
                    var child = new Bar();
                    if (child is not IParentBoundComponent) throw new Exception("scene scan would create another View");
                    using var parent = new Bar().Components;
                    using var view = ((IGeneratedViewBinding<BarView>)child).CreateView(null);
                    using var handle = parent.AddBorrowed(child, view);
                    child.OnEnable();
                    if (child.Input.text == "initial") throw new Exception("premature subscription");
                    parent.Resume();
                    if (child.Input.text != "initial" || !child.Input.interactable) throw new Exception("first display");
                    parent.Suspend();
                    child.OnDisable();
                    child.OnEnable();
                    handle.Bind(new Item { Name = "shop" });
                    view.Editable.Value = false;
                    if (child.Input.text != "initial" || !child.Input.interactable) throw new Exception("suspended write");
                    parent.Resume();
                    if (child.Input.text != "shop" || child.Input.interactable) throw new Exception("stale display");
                    child.Input.text = "changed";
                    if (view.Title.Value != "changed") throw new Exception("writeback lost");
                    handle.Dispose();
                    child.Input.text = "ignored";
                    if (view.Title.Value != "changed") throw new Exception("stale subscription");
                }
            }
            """);
        UnityBindingTestHarness.RunExercise(sample, "Bar");
    }
}
