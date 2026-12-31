namespace ObFramework.Test.Generator;

public class NativeControlBindingTest
{
    [TestCase("Godot")]
    [TestCase("UnrealSharp")]
    public void MissingBindViewIsReportedOnceForMultipleFields(string engine)
    {
        var controls = new PortableControls(engine);
        string source = $$"""
            using ObFramework.Plugins.UI.Controls;
            namespace {{controls.Native}} { public class {{controls.Node}} { } }
            public partial class Window : {{controls.Native}}.{{controls.Node}}
            {
                [UIBindData("Title")] public object Label;
                [UIBindCommand("BuyCommand")] public object Button;
            }
            """;
        BindingTestHarness.AssertError(engine, source, "OBFU106", "UIBindData(\"Title\")");
    }

    [TestCase("Godot")]
    [TestCase("UnrealSharp")]
    public void WindowReopenRefreshesStateAndSubscribesOnce(string engine)
    {
        BindingTestHarness.Run(engine, WindowSource(engine), "Window");
    }

    internal static string WindowSource(string engine)
    {
        var controls = new PortableControls(engine);
        return $$"""
            using ObFramework.Plugins.UI.Controls;
            using ObFramework.Core.ViewBinding;
            {{controls.Source}}

            public sealed class Game : AArchitecture<Game>
            {
                protected override void Init() { }
            }
            public interface IShop { }
            public partial class Shop : AUIView
            {
                [ObservableProperty] private string _title;
                public int Count;
                [RelayCommand] private void Buy() => Count++;
            }
            [BindView(typeof(Shop), typeof(IShop))]
            public partial class Window : {{controls.Node}}, IShop
            {
                [UIBindData(nameof(Shop.Title))] public {{controls.Label}} Title = new();
                [UIBindCommand(nameof(Shop.BuyCommand))] public {{controls.Button}} Buy = new();
                public static bool Run()
                {
                    var game = Game.Interface;
                    try { return Exercise(game); }
                    finally { game.Deinit(); }
                }

                private static bool Exercise(IArchitecture game)
                {
                    var window = new Window();
                    var view = ((IGeneratedViewBinding<Shop>)window).CreateView(game);
                    ((ICanSetArchitecture)view).SetArchitecture(game);
                    var bindings = (IGeneratedUIBinding)window;
                    bindings.Attach(view);
                    view.Title = "first";
                    bindings.RefreshBindings();
                    bindings.RefreshBindings();
                    window.Buy.Press();
                    if (window.Title.Text != "first" || view.Count != 1) return false;
                    bindings.SuspendBindings();
                    view.Title = "cached";
                    window.Buy.Press();
                    if (window.Title.Text != "first" || view.Count != 1) return false;
                    bindings.RefreshBindings();
                    window.Buy.Press();
                    bindings.Detach();
                    window.Buy.Press();
                    view.Title = "released";
                    return window.Title.Text == "cached" && view.Count == 2;
                }
            }
            """;
    }
}
