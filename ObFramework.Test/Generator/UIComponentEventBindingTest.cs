using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ObFramework.Test.Generator;

[TestFixture]
public sealed class UIComponentEventBindingTest
{
    private static readonly CSharpParseOptions CSharp9 = new(LanguageVersion.CSharp9);

    private static void RunWithAssemblies(BindingCompilation sample, string typeName, params Assembly[] dependencies)
    {
        ResolveEventHandler resolver = (_, args) => dependencies.FirstOrDefault(asm => asm.FullName == args.Name);
        AppDomain.CurrentDomain.AssemblyResolve += resolver;
        try
        {
            BindingTestHarness.RunExercise(sample, typeName);
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyResolve -= resolver;
        }
    }

    private static string EnginePreamble(string engine, out string controllerBase, out string attrNs, out string buttonType,
        out string labelType, out string pressCall)
    {
        if (engine == "Unity")
        {
            controllerBase = "UnityEngine.MonoBehaviour";
            attrNs = "ObFramework.Adapter.Unity.ViewBinding";
            buttonType = "UnityEngine.UI.Button";
            labelType = "UnityEngine.UI.Text";
            pressCall = "onClick.Invoke()";
            return "";
        }

        var controls = new PortableControls(engine);
        controllerBase = engine == "Godot" ? "Godot.Node" : "UnrealSharp.UMG.UUserWidget";
        attrNs = "ObFramework.Plugins.UI.Controls";
        buttonType = controls.Native + "." + controls.Button;
        labelType = controls.Native + "." + controls.Label;
        pressCall = "Press()";
        return controls.Source;
    }

    private const string SharedViewsSource = """
        using System;
        using System.Collections.Generic;
        using ObFramework.Core;
        using ObFramework.Plugins.UI;

        namespace Game.Shared
        {
            public sealed class ItemData : IUIData
            {
                public readonly string Id;
                public readonly int Price;
                public ItemData(string id, int price) { Id = id; Price = price; }
            }

            public delegate void CustomItemPicked(ItemData item);

            public sealed class TestArch : AArchitecture<TestArch>
            {
                protected override void Init() { }
            }

            public partial class ItemSlotView : AUIView
            {
                [ObservableProperty] private string _title = "";
                private ItemData _item;
                public event Action<ItemData> Clicked;
                public event CustomItemPicked CustomPicked;
                public event Action Cleared;
                public event Action<int> IndexReported;

                protected override void OnBind(IUIData data)
                {
                    _item = (ItemData)data;
                    Title = _item.Id;
                }

                [RelayCommand]
                private void Activate()
                {
                    if (_item != null) Clicked?.Invoke(_item);
                }

                public void RaiseCustom() => CustomPicked?.Invoke(_item);
                public void RaiseCleared() => Cleared?.Invoke();
                public void RaiseIndex(int index) => IndexReported?.Invoke(index);
            }

            public partial class BagView : AUIView
            {
                public readonly List<string> Selected = new List<string>();
                public readonly List<string> Custom = new List<string>();
                public int ClearCount;
                public long LastIndex;

                [RelayCommand]
                private void SelectItem(ItemData item) => Selected.Add(item.Id);

                [RelayCommand]
                private void PickCustom(ItemData item) => Custom.Add(item.Id);

                [RelayCommand]
                private void ResetSlot() => ClearCount++;

                [RelayCommand]
                private void RecordIndex(long index) => LastIndex = index;
            }

            public partial class ShopView : AUIView
            {
                public readonly List<string> Purchased = new List<string>();

                public sealed class BuyItemCommand : AUICommand
                {
                    private readonly ShopView _view;
                    private readonly ItemData _item;
                    public BuyItemCommand(ShopView view, ItemData item) : base(view, nameof(BuyItemCommand), item)
                    {
                        _view = view;
                        _item = item;
                    }
                    protected override void ExecuteCore() => _view.Purchased.Add($"{_item.Id}:{_item.Price}");
                }
            }
        }
        """;

    [Test]
    public void SharedViewsCompileWithoutNativeTypes()
    {
        // No engine surface or controller source is supplied to this compilation.
        BindingTestHarness.Compile("Godot", SharedViewsSource);
    }

    [TestCase("Unity")]
    [TestCase("Godot")]
    [TestCase("UnrealSharp")]
    public void SameSlotReportsDifferentCommandsPerParentWithStrongTypedPresentationCalls(string engine)
    {
        var preamble = EnginePreamble(engine, out var controllerBase, out var attrNs, out var buttonType, out var labelType, out var pressCall);
        var setTitleCheck = engine == "Unity" ? "slot.Title.text" : "slot.Title.Text";
        var source = $$"""
            using System;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using {{attrNs}};
            using ObFramework.Plugins.UI;
            using Game.Shared;

            public interface ISlot { }
            public interface IBag { }
            public interface IShop { }

            [BindView(typeof(ItemSlotView), typeof(ISlot))]
            public partial class ItemSlot : {{controllerBase}}, ISlot, IUIComponent
            {
                public UIComponentGroup Components { get; }
                public ItemSlot() => Components = new UIComponentGroup(this);
                public IArchitecture GetArchitecture() => TestArch.Interface;

                [UIBindData(nameof(ItemSlotView.Title))]
                public {{labelType}} Title = new {{labelType}}();

                [UIBindCommand(nameof(ItemSlotView.ActivateCommand))]
                public {{buttonType}} ActionButton = new {{buttonType}}();

                public string LastEffect;
                public int EffectCount;
                public void PlayEffect(string effect) { LastEffect = effect; EffectCount++; }
            }

            [BindView(typeof(BagView), typeof(IBag))]
            public partial class BagWindow : {{controllerBase}}, IBag, IUIComponent
            {
                public UIComponentGroup Components { get; }
                public BagWindow() => Components = new UIComponentGroup(this);
                public IArchitecture GetArchitecture() => TestArch.Interface;

                [UIBindComponentEvent(nameof(ItemSlotView.Clicked), nameof(BagView.SelectItemCommand))]
                [UIBindComponentEvent(nameof(ItemSlotView.CustomPicked), nameof(BagView.PickCustomCommand))]
                [UIBindComponentEvent(nameof(ItemSlotView.Cleared), nameof(BagView.ResetSlotCommand))]
                [UIBindComponentEvent(nameof(ItemSlotView.IndexReported), nameof(BagView.RecordIndexCommand))]
                public ItemSlot FeaturedSlot = new ItemSlot();

                public void Highlight() => FeaturedSlot.PlayEffect("select-glow");
            }

            [BindView(typeof(ShopView), typeof(IShop))]
            public partial class ShopWindow : {{controllerBase}}, IShop, IUIComponent
            {
                public UIComponentGroup Components { get; }
                public ShopWindow() => Components = new UIComponentGroup(this);
                public IArchitecture GetArchitecture() => TestArch.Interface;

                [UIBindComponentEvent(nameof(ItemSlotView.Clicked), nameof(ShopView.BuyItemCommand))]
                public ItemSlot FeaturedSlot = new ItemSlot();

                public void Celebrate() => FeaturedSlot.PlayEffect("buy-burst");
            }

            public static class Exercise
            {
                public static void Run()
                {
                    var arch = TestArch.Interface;
                    var bagWindow = new BagWindow();
                    var shopWindow = new ShopWindow();
                    var bagView = ((IGeneratedViewBinding<BagView>)bagWindow).CreateView(arch);
                    var shopView = ((IGeneratedViewBinding<ShopView>)shopWindow).CreateView(arch);
                    ((ICanSetArchitecture)bagView).SetArchitecture(arch);
                    ((ICanSetArchitecture)shopView).SetArchitecture(arch);

                    var bagSlotView = new ItemSlotView();
                    var shopSlotView = new ItemSlotView();
                    ((ICanSetArchitecture)bagSlotView).SetArchitecture(arch);
                    ((ICanSetArchitecture)shopSlotView).SetArchitecture(arch);

                    {{(engine == "Unity" ? "if (bagWindow.FeaturedSlot is not IParentBoundComponent) throw new Exception(\"Unity child must skip scene scan\");" : "")}}

                    bagWindow.Components.SetContext(bagView);
                    shopWindow.Components.SetContext(shopView);
                    var bagSlotHandle = bagWindow.Components.AddOwned(bagWindow.FeaturedSlot, bagSlotView);
                    var shopSlotHandle = shopWindow.Components.AddOwned(shopWindow.FeaturedSlot, shopSlotView);
                    bagSlotHandle.Bind(new ItemData("potion", 10));
                    shopSlotHandle.Bind(new ItemData("sword", 50));

                    bagWindow.Components.Resume();
                    shopWindow.Components.Resume();

                    var slot = bagWindow.FeaturedSlot;
                    if ({{setTitleCheck}} != "potion") throw new Exception("bag title mismatch");

                    bagWindow.FeaturedSlot.ActionButton.{{pressCall}};
                    shopWindow.FeaturedSlot.ActionButton.{{pressCall}};
                    if (bagView.Selected.Count != 1 || bagView.Selected[0] != "potion") throw new Exception("bag select");
                    if (shopView.Purchased.Count != 1 || shopView.Purchased[0] != "sword:50") throw new Exception("shop purchase");

                    bagSlotView.RaiseCustom();
                    bagSlotView.RaiseCleared();
                    bagSlotView.RaiseIndex(42);
                    if (bagView.Custom.Count != 1 || bagView.Custom[0] != "potion") throw new Exception("custom delegate");
                    if (bagView.ClearCount != 1) throw new Exception("parameterless event");
                    if (bagView.LastIndex != 42L) throw new Exception("implicit conversion");

                    bagSlotHandle.Bind(new ItemData("elixir", 99));
                    bagWindow.FeaturedSlot.ActionButton.{{pressCall}};
                    if (bagView.Selected.Count != 2 || bagView.Selected[1] != "elixir") throw new Exception("rebind payload");

                    bagWindow.Components.Suspend();
                    bagWindow.FeaturedSlot.ActionButton.{{pressCall}};
                    if (bagView.Selected.Count != 2) throw new Exception("suspended event leaked");
                    bagWindow.Components.Resume();
                    bagWindow.Components.Suspend();
                    bagWindow.Components.Resume();
                    bagWindow.FeaturedSlot.ActionButton.{{pressCall}};
                    if (bagView.Selected.Count != 3 || bagView.Selected[2] != "elixir") throw new Exception("duplicate event");

                    bagWindow.Highlight();
                    shopWindow.Celebrate();
                    if (bagWindow.FeaturedSlot.LastEffect != "select-glow" || bagWindow.FeaturedSlot.EffectCount != 1)
                        throw new Exception("bag presentation call");
                    if (shopWindow.FeaturedSlot.LastEffect != "buy-burst" || shopWindow.FeaturedSlot.EffectCount != 1)
                        throw new Exception("shop presentation call");

                    bagWindow.Components.Dispose();
                    shopWindow.Components.Dispose();
                }
            }
            """;

        // Include SharedViewsSource directly because the binding generators require View source declarations in the same compilation.
        var extras = preamble.Length == 0 ? new[] { SharedViewsSource } : new[] { preamble, SharedViewsSource };
        BindingTestHarness.Run(engine, source, "Exercise", extras);
    }

    [Test]
    public void UnityAsyncCommandOverloadsShadowedEventAndPrecompiledChildWorkEndToEnd()
    {
        var childLibrary = BindingTestHarness.CreateCompilation("Unity", """
            using System;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Plugins.UI;

            namespace Precompiled
            {
                public class BaseSlotView : AUIView
                {
                    public event Action<object> Picked;
                    public void TriggerBase(object value) => Picked?.Invoke(value);
                }

                public sealed class ExtSlotView : BaseSlotView
                {
                    public new event Action<string> Picked;
                    public void Trigger(string id) => Picked?.Invoke(id);
                }

                public sealed class ExtSlot : UnityEngine.MonoBehaviour, IUIComponent, IGeneratedViewBinding<ExtSlotView>, ObFramework.Plugins.UI.Controls.IGeneratedUIBinding
                {
                    public UIComponentGroup Components { get; }
                    public ExtSlot() => Components = new UIComponentGroup(this);
                    public IArchitecture GetArchitecture() => null;
                    public Type ControllerType => typeof(ExtSlot);
                    public ExtSlotView CreateView(IArchitecture architecture) => new ExtSlotView();
                    public void Attach(AUIView view) { }
                    public void RefreshBindings() { }
                    public void SuspendBindings() { }
                    public void Detach() { }
                }
            }
            """);
        using var libStream = new MemoryStream();
        var emitted = childLibrary.Emit(libStream);
        Assert.That(emitted.Success, Is.True, BindingTestHarness.FormatDiagnostics(emitted.Diagnostics));
        var libBytes = libStream.ToArray();
        var libRef = MetadataReference.CreateFromImage(libBytes);
        var libAsm = Assembly.Load(libBytes);

        const string parentSource = """
            using System;
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Adapter.Unity.ViewBinding;
            using ObFramework.Plugins.UI;
            using Precompiled;

            public interface IShop { }
            public sealed class Arch : AArchitecture<Arch> { protected override void Init() { } }

            public partial class AsyncShopView : AUIView
            {
                public readonly List<string> Bought = new List<string>();
                public readonly List<string> Overloaded = new List<string>();
                public TaskCompletionSource<bool> Done = new TaskCompletionSource<bool>();

                [RelayCommand]
                private async Task BuyAsync(string id, CancellationToken ct)
                {
                    await Task.Yield();
                    Bought.Add(id);
                    Done.TrySetResult(true);
                }

                public sealed class PickCommand : AUICommand
                {
                    private readonly AsyncShopView _view;
                    private readonly string _label;
                    public PickCommand(AsyncShopView view, int count) : base(view, nameof(PickCommand), count)
                    {
                        _view = view;
                        _label = "int:" + count;
                    }
                    public PickCommand(AsyncShopView view, string id) : base(view, nameof(PickCommand), id)
                    {
                        _view = view;
                        _label = "str:" + id;
                    }
                    protected override void ExecuteCore() => _view.Overloaded.Add(_label);
                }
            }

            [BindView(typeof(AsyncShopView), typeof(IShop))]
            public partial class AsyncShopWindow : UnityEngine.MonoBehaviour, IShop, IUIComponent
            {
                public UIComponentGroup Components { get; }
                public AsyncShopWindow() => Components = new UIComponentGroup(this);
                public IArchitecture GetArchitecture() => Arch.Interface;

                [UIBindComponentEvent(nameof(ExtSlotView.Picked), nameof(AsyncShopView.BuyCommand))]
                public ExtSlot AsyncSlot = new ExtSlot();

                [UIBindComponentEvent(nameof(ExtSlotView.Picked), nameof(AsyncShopView.PickCommand))]
                public ExtSlot OverloadSlot = new ExtSlot();
            }

            public static class Exercise
            {
                public static async Task Run()
                {
                    var win = new AsyncShopWindow();
                    var view = new AsyncShopView();
                    var slotView = new ExtSlotView();
                    var overloadView = new ExtSlotView();
                    var arch = Arch.Interface;
                    ((ICanSetArchitecture)view).SetArchitecture(arch);
                    win.Components.SetContext(view);
                    using var h1 = win.Components.AddBorrowed(win.AsyncSlot, slotView);
                    using var h2 = win.Components.AddBorrowed(win.OverloadSlot, overloadView);
                    win.Components.Resume();
                    slotView.Trigger("hat");
                    overloadView.Trigger("boots");
                    await view.Done.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    if (view.Bought.Count != 1 || view.Bought[0] != "hat") throw new Exception("async buy failed");
                    if (view.Overloaded.Count != 1 || view.Overloaded[0] != "str:boots") throw new Exception("second ctor overload failed");
                    win.Components.Dispose();
                    slotView.Trigger("ignored");
                    overloadView.Trigger("ignored");
                    if (view.Bought.Count != 1 || view.Overloaded.Count != 1) throw new Exception("disposed event leaked");
                }
            }
            """;

        var sample = BindingTestHarness.Generate("Unity", BindingTestHarness.CreateCompilation("Unity", parentSource).AddReferences(libRef));
        Assert.That(sample.GeneratorDiagnostics, Is.Empty, BindingTestHarness.FormatDiagnostics(sample.GeneratorDiagnostics));
        Assert.That(sample.EmitResult!.Success, Is.True, BindingTestHarness.FormatDiagnostics(sample.EmitResult.Diagnostics));
        RunWithAssemblies(sample, "Exercise", libAsm);
    }

    [Test]
    public void ValueOnlyConstructorIsUsedWhenViewAndValueOverloadIsIncompatible()
    {
        var (source, _) = BuildDiagnosticCase("DualCtorMismatch");
        var valid = source.Replace("public DualCommand(ParentView view) : base(view, nameof(DualCommand))",
            "public DualCommand(string id) : base(new ParentView(), nameof(DualCommand), id)");
        BindingTestHarness.Compile("Unity", valid);
    }

    [Test]
    public void IncrementalGeneratorCachesUnchangedOutputAndUpdatesOnAttributeEdit()
    {
        var initial = BaseDeclarations() + """
            [BindView(typeof(ParentView), typeof(IParent))]
            public partial class CachedWindow : UnityEngine.MonoBehaviour, IParent, IUIComponent
            {
                public UIComponentGroup Components { get; }
                public IArchitecture GetArchitecture() => null;
                [UIBindComponentEvent(nameof(SlotView.Clicked), nameof(ParentView.SelectCommand))]
                public GoodSlot Slot;
            }
            """;

        var compilation = BindingTestHarness.CreateCompilation("Unity", initial);
        var generator = new ObFramework.Generator.Unity.UIComponentEventGenerator();
        var options = new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new[] { generator.AsSourceGenerator() }, parseOptions: CSharp9, driverOptions: options);

        driver = driver.RunGenerators(compilation);
        var first = driver.GetRunResult().Results.Single();
        Assert.That(first.GeneratedSources.Single().HintName, Does.EndWith(".UIComponentEvents.g.cs"));
        var firstSource = first.GeneratedSources.Single().SourceText.ToString();

        // Identical second run must reuse cached output.
        driver = driver.RunGenerators(compilation);
        var second = driver.GetRunResult().Results.Single();
        Assert.That(second.TrackedOutputSteps.Values.SelectMany(steps => steps).SelectMany(s => s.Outputs)
            .All(o => o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged), Is.True);

        // Changing target command must regenerate with the new command name.
        var editedTree = compilation.SyntaxTrees.Last();
        var updatedTree = CSharpSyntaxTree.ParseText(initial.Replace("SelectCommand", "ClearCommand"), CSharp9);
        driver = driver.RunGenerators(compilation.ReplaceSyntaxTree(editedTree, updatedTree));
        var third = driver.GetRunResult().Results.Single();
        var thirdSource = third.GeneratedSources.Single().SourceText.ToString();
        Assert.That(thirdSource, Is.Not.EqualTo(firstSource));
        Assert.That(thirdSource, Does.Contain("ClearCommand"));
    }

    [TestCase("MissingBindView", "OBFU106")]
    [TestCase("ParentNotComponent", "OBFU108")]
    [TestCase("FieldNotComponent", "OBFU101")]
    [TestCase("FieldIsWindow", "OBFU101")]
    [TestCase("FieldWithoutBindView", "OBFU101")]
    [TestCase("StaticField", "OBFU108")]
    [TestCase("EmptyEventName", "OBFU107")]
    [TestCase("MissingEvent", "OBFU102")]
    [TestCase("HiddenEvent", "OBFU102")]
    [TestCase("AmbiguousConstructor", "OBFU108")]
    [TestCase("PrivateEvent", "OBFU108")]
    [TestCase("StaticEvent", "OBFU108")]
    [TestCase("TwoParamEvent", "OBFU108")]
    [TestCase("NonVoidEvent", "OBFU108")]
    [TestCase("RefParamEvent", "OBFU108")]
    [TestCase("DuplicateEvent", "OBFU105")]
    [TestCase("BadCommandSuffix", "OBFU107")]
    [TestCase("MissingCommand", "OBFU102")]
    [TestCase("PlainICommand", "OBFU108")]
    [TestCase("IncompatiblePayload", "OBFU104")]
    [TestCase("NarrowingPayload", "OBFU104")]
    [TestCase("NoArgEventToValueCommand", "OBFU104")]
    [TestCase("DualCtorMismatch", "OBFU104")]
    public void InvalidDeclarationsReportPreciseDiagnostics(string scenario, string expectedId)
    {
        var (source, marker) = BuildDiagnosticCase(scenario);
        BindingTestHarness.AssertError("Unity", source, expectedId, marker);
    }

    [TestCase("Godot", "MissingBindView", "OBFU106")]
    [TestCase("Godot", "FieldIsWindow", "OBFU101")]
    [TestCase("Godot", "IncompatiblePayload", "OBFU104")]
    [TestCase("UnrealSharp", "MissingBindView", "OBFU106")]
    [TestCase("UnrealSharp", "FieldIsWindow", "OBFU101")]
    [TestCase("UnrealSharp", "IncompatiblePayload", "OBFU104")]
    public void CoreDiagnosticsMatchOnPortableEngines(string engine, string scenario, string expectedId)
    {
        var preamble = EnginePreamble(engine, out var controllerBase, out var attrNs, out _, out _, out _);
        var (unitySource, marker) = BuildDiagnosticCase(scenario);
        var ported = unitySource
            .Replace("ObFramework.Adapter.Unity.ViewBinding", attrNs)
            .Replace("UnityEngine.MonoBehaviour", controllerBase);
        BindingTestHarness.AssertError(engine, ported, expectedId, marker, preamble);
    }

    private static (string Source, string Marker) BuildDiagnosticCase(string scenario)
    {
        var (eventName, command) = scenario switch
        {
            "EmptyEventName" => ("", "SelectCommand"),
            "MissingEvent" => ("NoSuchEvent", "SelectCommand"),
            "HiddenEvent" => ("Hidden", "SelectCommand"),
            "AmbiguousConstructor" => ("Clicked", "AmbiguousCommand"),
            "PrivateEvent" => ("Secret", "SelectCommand"),
            "StaticEvent" => ("GlobalPing", "SelectCommand"),
            "TwoParamEvent" => ("Pair", "SelectCommand"),
            "NonVoidEvent" => ("Query", "SelectCommand"),
            "RefParamEvent" => ("ByRef", "TakeIntCommand"),
            "BadCommandSuffix" => ("Clicked", "Select"),
            "MissingCommand" => ("Clicked", "MissingCommand"),
            "PlainICommand" => ("Clicked", "PlainCommand"),
            "IncompatiblePayload" => ("Clicked", "TakeIntCommand"),
            "NarrowingPayload" => ("LongValue", "TakeIntCommand"),
            "NoArgEventToValueCommand" => ("Ping", "SelectCommand"),
            "DualCtorMismatch" => ("Clicked", "DualCommand"),
            _ => ("Clicked", "SelectCommand")
        };
        var fieldType = scenario switch
        {
            "FieldNotComponent" => "string",
            "FieldIsWindow" => "ChildWindow",
            "FieldWithoutBindView" => "UnboundSlot",
            "StaticField" => "static GoodSlot",
            _ => "GoodSlot"
        };
        var bind = scenario == "MissingBindView" ? "" : "[BindView(typeof(ParentView), typeof(IParent))]";
        var component = scenario == "ParentNotComponent" ? "" : ", IUIComponent";
        const string duplicate = "UIBindComponentEvent(\"Clicked\", \"ClearCommand\")";
        var second = scenario == "DuplicateEvent" ? $"[{duplicate}]" : "";
        var marker = scenario == "DuplicateEvent" ? duplicate :
            fieldType == "GoodSlot" ? "UIBindComponentEvent(" : "Slot;";
        return (BaseDeclarations() + $$"""
            {{bind}}
            public partial class BadWindow : UnityEngine.MonoBehaviour, IParent{{component}}
            {
                public UIComponentGroup Components { get; }
                public IArchitecture GetArchitecture() => null;
                [UIBindComponentEvent("{{eventName}}", "{{command}}")]
                {{second}}
                public {{fieldType}} Slot;
            }
            """, marker);
    }

    private static string BaseDeclarations() => """
        using System;
        using ObFramework.Core;
        using ObFramework.Core.ViewBinding;
        using ObFramework.Adapter.Unity.ViewBinding;
        using ObFramework.Plugins.UI;

        public interface ISlot { }
        public interface IParent { }
        public delegate void RefHandler(ref int value);

        public class BaseSlotView : AUIView { public event Action<string> Hidden; }
        public partial class SlotView : BaseSlotView
        {
            public new string Hidden;
            public event Action<string> Clicked;
            public event Action<long> LongValue;
            public event Action Ping;
            private event Action<string> Secret;
            public static event Action<string> GlobalPing;
            public event Action<string, int> Pair;
            public event Func<int> Query;
            public event RefHandler ByRef;
        }

        [BindView(typeof(SlotView), typeof(ISlot))]
        public partial class GoodSlot : UnityEngine.MonoBehaviour, ISlot, IUIComponent
        {
            public UIComponentGroup Components { get; }
            public IArchitecture GetArchitecture() => null;
        }

        public class UnboundSlot : UnityEngine.MonoBehaviour, IUIComponent
        {
            public UIComponentGroup Components { get; }
            public IArchitecture GetArchitecture() => null;
        }

        [BindView(typeof(SlotView), typeof(ISlot))]
        public partial class ChildWindow : UnityEngine.MonoBehaviour, ISlot, IUIComponent, IUIWindow
        {
            public UIComponentGroup Components { get; }
            public EUILevel Level => EUILevel.Common;
            public IArchitecture GetArchitecture() => null;
        }

        public partial class ParentView : AUIView
        {
            [RelayCommand] private void Select(string id) { }
            [RelayCommand] private void TakeInt(int value) { }
            [RelayCommand] private void Clear() { }
            public sealed class PlainCommand : ACommand { public override void Execute() { } }
            public sealed class AmbiguousCommand : AUICommand
            {
                public AmbiguousCommand(ParentView view, IComparable value) : base(view, nameof(AmbiguousCommand), value) { }
                public AmbiguousCommand(ParentView view, ICloneable value) : base(view, nameof(AmbiguousCommand), value) { }
                protected override void ExecuteCore() { }
            }
            public sealed class DualCommand : AUICommand
            {
                public DualCommand(ParentView view) : base(view, nameof(DualCommand)) { }
                public DualCommand(ParentView view, int count) : base(view, nameof(DualCommand), count) { }
                protected override void ExecuteCore() { }
            }
        }
        """;
}
