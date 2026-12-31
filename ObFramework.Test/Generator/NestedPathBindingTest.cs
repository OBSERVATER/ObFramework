using Microsoft.CodeAnalysis;

namespace ObFramework.Test.Generator;

[TestFixture]
public sealed class NestedPathBindingTest
{
    private const string SharedModels = """
        using System;
        using System.Collections.Generic;
        using System.ComponentModel;
        using ObFramework.Core;
        using ObFramework.Plugins.UI;

        namespace NestedPathSample
        {
            public enum Rarity
            {
                Common = 0,
                Rare = 1,
                Epic = 2,
            }

            public struct ItemMeta
            {
                public string Tag;
                public ItemMeta(string tag) => Tag = tag;
            }

            public sealed class TrackingBindable<T> : IBindableProperty<T>
            {
                private T _value;
                private event Action<T> _changed;
                public int BindCalls;
                public int UnBindCalls;
                public int ActiveSubscribers;
                public int SetterCalls;
                public Action<T> LastSnapshot;

                public TrackingBindable(T initial) => _value = initial;

                T IReadonlyBindableProperty<T>.Value => Current;
                T IBindableProperty<T>.Value { get => Current; set => Current = value; }

                public T Current
                {
                    get => _value;
                    set
                    {
                        SetterCalls++;
                        if (EqualityComparer<T>.Default.Equals(_value, value)) return;
                        _value = value;
                        var snapshot = _changed;
                        LastSnapshot = snapshot;
                        snapshot?.Invoke(_value);
                    }
                }

                public void SetWithoutEvent(T val) => _value = val;

                public void InvokeSnapshot(Action<T> snapshot, T value) => snapshot?.Invoke(value);

                public void Bind(Action<T> onEvent, bool trigger = false)
                {
                    BindCalls++;
                    ActiveSubscribers++;
                    _changed += onEvent;
                    if (trigger) onEvent(_value);
                }

                public void UnBind(Action<T> onEvent)
                {
                    UnBindCalls++;
                    ActiveSubscribers--;
                    _changed -= onEvent;
                }
            }

            public sealed class ItemStats : INotifyPropertyChanged
            {
                private string _title;
                private int _price;
                private bool _locked;
                private float _weight;
                private Rarity? _rarity;
                private ItemMeta? _meta;
                private PropertyChangedEventHandler _changed;
                public int SubscriberCount;
                public PropertyChangedEventHandler LastSnapshot;

                event PropertyChangedEventHandler INotifyPropertyChanged.PropertyChanged
                {
                    add { SubscriberCount++; _changed += value; }
                    remove { SubscriberCount--; _changed -= value; }
                }

                public TrackingBindable<string> Subtitle { get; }

                public ItemStats(string title, string subtitle, int price, bool locked, float weight, Rarity? rarity, ItemMeta? meta = null)
                {
                    _title = title;
                    Subtitle = new TrackingBindable<string>(subtitle);
                    _price = price;
                    _locked = locked;
                    _weight = weight;
                    _rarity = rarity;
                    _meta = meta;
                }

                public string Title
                {
                    get => _title;
                    set
                    {
                        if (_title == value) return;
                        _title = value;
                        Raise(nameof(Title));
                    }
                }

                public int Price
                {
                    get => _price;
                    set
                    {
                        if (_price == value) return;
                        _price = value;
                        Raise(nameof(Price));
                    }
                }

                public bool Locked
                {
                    get => _locked;
                    set
                    {
                        if (_locked == value) return;
                        _locked = value;
                        Raise(nameof(Locked));
                    }
                }

                public float Weight
                {
                    get => _weight;
                    set
                    {
                        if (Math.Abs(_weight - value) < 0.0001f) return;
                        _weight = value;
                        Raise(nameof(Weight));
                    }
                }

                public Rarity? Rarity
                {
                    get => _rarity;
                    set
                    {
                        if (_rarity == value) return;
                        _rarity = value;
                        Raise(nameof(Rarity));
                    }
                }

                public ItemMeta? Meta
                {
                    get => _meta;
                    set
                    {
                        _meta = value;
                        Raise(nameof(Meta));
                    }
                }

                public void Raise(string name)
                {
                    var snapshot = _changed;
                    LastSnapshot = snapshot;
                    snapshot?.Invoke(this, new PropertyChangedEventArgs(name));
                }

                public void InvokeSnapshot(PropertyChangedEventHandler snapshot, string name) =>
                    snapshot?.Invoke(this, new PropertyChangedEventArgs(name));
            }

            public partial class DetailSubView : AUIView
            {
                [ObservableProperty] private string _note = "note";
            }

            public sealed class ShopItem : INotifyPropertyChanged
            {
                private ItemStats _stats;
                private DetailSubView _subView;
                private PropertyChangedEventHandler _changed;
                public int SubscriberCount;

                event PropertyChangedEventHandler INotifyPropertyChanged.PropertyChanged
                {
                    add { SubscriberCount++; _changed += value; }
                    remove { SubscriberCount--; _changed -= value; }
                }

                public ShopItem(ItemStats stats, DetailSubView subView = null)
                {
                    _stats = stats;
                    _subView = subView;
                }

                public ItemStats Stats
                {
                    get => _stats;
                    set
                    {
                        if (ReferenceEquals(_stats, value)) return;
                        _stats = value;
                        _changed?.Invoke(this, new PropertyChangedEventArgs(nameof(Stats)));
                    }
                }

                public DetailSubView SubView
                {
                    get => _subView;
                    set
                    {
                        if (ReferenceEquals(_subView, value)) return;
                        _subView = value;
                        _changed?.Invoke(this, new PropertyChangedEventArgs(nameof(SubView)));
                    }
                }
            }

            public partial class ShopDetailView : AUIView
            {
                public TrackingBindable<ShopItem> Selected { get; } = new TrackingBindable<ShopItem>(null);
                public ShopItem ManualRoot { get; private set; }
                [ObservableProperty] private ShopItem _primaryItem;
                [ObservableProperty] private ShopItem _altItem;
                [ObservableProperty] private bool _useAlt;
                [ObservableProperty] public ShopItem ComputedRoot => _useAlt ? _altItem : _primaryItem;

                public void SetManualRoot(ShopItem item)
                {
                    ManualRoot = item;
                    NotifyPropertyChanged(nameof(ManualRoot));
                }
            }

            public static class PriceConverter
            {
                public static bool TryParsePrice(string raw, out int value) =>
                    int.TryParse(raw, out value) && value >= 0;
            }

            public static class Check
            {
                public static void Require(bool condition, string message)
                {
                    if (!condition) throw new Exception(message);
                }
            }
        }
        """;

    [TestCase("Unity")]
    [TestCase("Godot")]
    [TestCase("UnrealSharp")]
    public void MultiLevelNestedPathFollowsSwapsClearsNullsRejectsStaleCallbacksAndWritesBack(string engine)
    {
        var unity = engine == "Unity";
        var portable = unity ? null : new PortableControls(engine);
        var controlsSource = unity ? string.Empty : portable!.Source;
        var baseController = unity ? "UnityEngine.MonoBehaviour" : portable!.Native + "." + portable.Node;
        var labelType = unity ? "UnityEngine.UI.Text" : portable!.Native + "." + portable.Label;
        var inputType = unity ? "UnityEngine.UI.InputField" : portable!.Native + "." + portable.Input;
        var toggleType = unity ? "UnityEngine.UI.Toggle" : portable!.Native + "." + portable.Toggle;
        var sliderType = unity ? "UnityEngine.UI.Slider" : portable!.Native + "." + portable.Slider;
        var labelText = unity ? "text" : "Text";
        var inputText = unity ? "text" : "Text";
        var toggleVal = unity ? "isOn" : "Value";
        var sliderVal = unity ? "value" : "Value";
        var bindNs = unity ? "ObFramework.Adapter.Unity.ViewBinding" : "ObFramework.Plugins.UI.Controls";
        var extraTargetType = unity ? "UnityEngine.UI.Text" : portable!.Native + "." + portable.Label;
        var extraTargetProp = unity ? "text" : "Text";

        var source = $$"""
            using System;
            using System.Collections.Generic;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Plugins.UI;
            using {{bindNs}};
            using NestedPathSample;

            namespace NestedPathSample
            {
                public interface IShopDetail { }

                [BindView(typeof(ShopDetailView), typeof(IShopDetail))]
                public partial class ShopDetailController : {{baseController}}, IShopDetail
                {
                    public readonly List<string> ParseErrors = new List<string>();

                    partial void OnBindingParseError(string fieldName, string propertyName, object rawValue)
                        => ParseErrors.Add(fieldName + ":" + propertyName + ":" + rawValue);

                    [UIBindData("Selected.Stats.Title", Format = "[{0}]")]
                    public {{labelType}} TitleLabel = new {{labelType}}();

                    [UIBindData("Selected.Stats.Subtitle", Mode = UIBindMode.TwoWay)]
                    public {{inputType}} SubtitleInput = new {{inputType}}();

                    [UIBindData("Selected.Stats.Price", Mode = UIBindMode.TwoWay, ConvertBack = nameof(PriceConverter.TryParsePrice), ConverterType = typeof(PriceConverter))]
                    public {{inputType}} PriceInput = new {{inputType}}();

                    [UIBindData("Selected.Stats.Locked", Invert = true)]
                    public {{toggleType}} UnlockedToggle = new {{toggleType}}();

                    [UIBindData("Selected.Stats.Weight")]
                    public {{sliderType}} WeightSlider = new {{sliderType}}();

                    [UIBindData("Selected.Stats.Rarity", Map = new object[] { Rarity.Common, "C", Rarity.Rare, "R", Rarity.Epic, "E" }, DefaultValue = "N/A")]
                    public {{labelType}} RarityLabel = new {{labelType}}();

                    [UIBindData("Selected.Stats.Meta.Tag")]
                    public {{labelType}} MetaLabel = new {{labelType}}();

                    [UIBindData("Selected.SubView.Note")]
                    public {{labelType}} SubNoteLabel = new {{labelType}}();

                    [UIBindData("ManualRoot.Stats.Title")]
                    public {{labelType}} ManualTitleLabel = new {{labelType}}();

                    [UIBindData("ComputedRoot.Stats.Title")]
                    public {{labelType}} ComputedTitleLabel = new {{labelType}}();

                    [UIBindData("Selected.Stats.Title", Target = "{{extraTargetProp}}")]
                    public {{extraTargetType}} ExplicitTitle = new {{extraTargetType}}();

                    public static void Run()
                    {
                        var controller = new ShopDetailController();
                        // The old listener is in the event snapshot when the first listener reopens the view.
                        void ReopenOnInput(string value)
                        {
                            if (value != "777") return;
                            {{(unity ? "controller.OnDisable(); controller.OnEnable();" : "var current = (IGeneratedUIBinding)controller; current.SuspendBindings(); current.RefreshBindings();")}}
                        }
                        {{(unity ? "controller.PriceInput.onValueChanged.AddListener(ReopenOnInput);" : "controller.PriceInput.TextChanged += ReopenOnInput;")}}
                        using var view = ((IGeneratedViewBinding<ShopDetailView>)controller).CreateView(null);
                        {{(unity ? "controller.OnEnable();" : "var binding = (IGeneratedUIBinding)controller; binding.Attach(view); binding.RefreshBindings();")}}

                        // Initial null clears every control and skips Format/Map/Invert.
                        Check.Require(controller.TitleLabel.{{labelText}} == string.Empty, "initial title clear");
                        Check.Require(controller.SubtitleInput.{{inputText}} == string.Empty, "initial subtitle clear");
                        Check.Require(controller.PriceInput.{{inputText}} == string.Empty, "initial price clear");
                        Check.Require(!controller.UnlockedToggle.{{toggleVal}}, "initial toggle clear");
                        Check.Require(Math.Abs(controller.WeightSlider.{{sliderVal}}) < 0.0001, "initial slider clear");
                        Check.Require(controller.RarityLabel.{{labelText}} == string.Empty, "initial rarity clear");
                        Check.Require(controller.MetaLabel.{{labelText}} == string.Empty, "initial meta clear");
                        Check.Require(controller.SubNoteLabel.{{labelText}} == string.Empty, "initial subview clear");
                        Check.Require(controller.ExplicitTitle.{{extraTargetProp}} == string.Empty, "initial explicit clear");

                        // Writeback while path is null safely no-ops.
                        {{(unity ? "controller.SubtitleInput.text = \"ghost\";" : "controller.SubtitleInput.SimulateInput(\"ghost\");")}}
                        {{(unity ? "controller.PriceInput.text = \"99\";" : "controller.PriceInput.SimulateInput(\"99\");")}}

                        var sub1 = new DetailSubView { Note = "sub1" };
                        var stats1 = new ItemStats("Sword", "Sharp", 100, locked: true, weight: 3.5f, rarity: Rarity.Rare, meta: new ItemMeta("Iron"));
                        var item1 = new ShopItem(stats1, sub1);
                        view.Selected.Current = item1;

                        Check.Require(controller.TitleLabel.{{labelText}} == "[Sword]", "item1 title");
                        Check.Require(controller.SubtitleInput.{{inputText}} == "Sharp", "item1 subtitle");
                        Check.Require(controller.PriceInput.{{inputText}} == "100", "item1 price");
                        Check.Require(!controller.UnlockedToggle.{{toggleVal}}, "item1 inverted locked");
                        Check.Require(Math.Abs(controller.WeightSlider.{{sliderVal}} - 3.5) < 0.001, "item1 weight");
                        Check.Require(controller.RarityLabel.{{labelText}} == "R", "item1 rarity");
                        Check.Require(controller.MetaLabel.{{labelText}} == "Iron", "item1 meta");
                        Check.Require(controller.SubNoteLabel.{{labelText}} == "sub1", "item1 subview");
                        Check.Require(controller.ExplicitTitle.{{extraTargetProp}} == "Sword", "item1 explicit");

                        // Steady-state leaf update must not re-subscribe unchanged intermediates.
                        var rootBinds = view.Selected.BindCalls;
                        var leafBinds = stats1.Subtitle.BindCalls;
                        stats1.Subtitle.Current = "Sharper";
                        Check.Require(controller.SubtitleInput.{{inputText}} == "Sharper", "leaf update");
                        Check.Require(view.Selected.BindCalls == rootBinds && stats1.Subtitle.BindCalls == leafBinds, "no duplicate bind");

                        // Valid path with null nullable-leaf uses Map DefaultValue; null nullable-struct intermediate clears.
                        stats1.Rarity = null;
                        stats1.Meta = null;
                        Check.Require(controller.RarityLabel.{{labelText}} == "N/A", "null leaf uses map default");
                        Check.Require(controller.MetaLabel.{{labelText}} == string.Empty, "null struct intermediate clears");

                        // TwoWay valid writeback + leaf BindableProperty echo suppression + invalid parse keeps draft.
                        var beforeWrite = stats1.Subtitle.SetterCalls;
                        {{(unity ? "controller.SubtitleInput.text = \"Dull\";" : "controller.SubtitleInput.SimulateInput(\"Dull\");")}}
                        Check.Require(stats1.Subtitle.Current == "Dull" && stats1.Subtitle.SetterCalls == beforeWrite + 1, "subtitle writeback");
                        {{(unity ? "controller.PriceInput.text = \"-5\";" : "controller.PriceInput.SimulateInput(\"-5\");")}}
                        Check.Require(stats1.Price == 100, "invalid price keeps model");
                        Check.Require(controller.PriceInput.{{inputText}} == "-5", "invalid price keeps draft");
                        Check.Require(controller.ParseErrors.Count == 1 && controller.ParseErrors[0] == "PriceInput:Selected.Stats.Price:-5",
                            "parse error reports full path: " + string.Join(",", controller.ParseErrors));
                        {{(unity ? "controller.PriceInput.text = \"250\";" : "controller.PriceInput.SimulateInput(\"250\");")}}
                        Check.Require(stats1.Price == 250, "valid price writeback");

                        controller.PriceInput.{{inputText}} = "777";
                        Check.Require(stats1.Price == 250, "previous input snapshot ignored after reopening");

                        // Swap middle node (Stats) and verify old snapshots/events are rejected.
                        var oldTitleSnapshot = stats1.LastSnapshot;
                        var oldSubSnapshot = stats1.Subtitle.LastSnapshot;
                        var stats2 = new ItemStats("Shield", "Heavy", 400, locked: false, weight: 8f, rarity: Rarity.Epic, meta: new ItemMeta("Oak"));
                        item1.Stats = stats2;
                        Check.Require(controller.TitleLabel.{{labelText}} == "[Shield]", "swapped title");
                        Check.Require(controller.SubtitleInput.{{inputText}} == "Heavy", "swapped subtitle");
                        Check.Require(controller.UnlockedToggle.{{toggleVal}}, "swapped unlocked");
                        Check.Require(stats1.SubscriberCount == 0 && stats1.Subtitle.ActiveSubscribers == 0, "old stats unsubscribed");

                        stats1.Title = "Stale";
                        stats1.Subtitle.Current = "StaleSub";
                        stats1.InvokeSnapshot(oldTitleSnapshot, nameof(ItemStats.Title));
                        stats1.Subtitle.InvokeSnapshot(oldSubSnapshot, "StaleSnap");
                        Check.Require(controller.TitleLabel.{{labelText}} == "[Shield]" && controller.SubtitleInput.{{inputText}} == "Heavy", "stale ignored");

                        // Writeback after swap touches only stats2.
                        {{(unity ? "controller.SubtitleInput.text = \"Reinforced\";" : "controller.SubtitleInput.SimulateInput(\"Reinforced\");")}}
                        Check.Require(stats2.Subtitle.Current == "Reinforced" && stats1.Subtitle.Current == "StaleSub", "writeback targets new object");

                        // Background dispatch and inline-fallback worker guard.
                        var queue = new Queue<Action>();
                        UIBindingDispatch.ConfigureMainThread(Environment.CurrentManagedThreadId + 999999, action => queue.Enqueue(action));
                        try
                        {
                            stats2.Title = "Queued";
                            Check.Require(controller.TitleLabel.{{labelText}} == "[Shield]", "worker did not write directly");
                            // Swap away while queued update is still pending.
                            stats2.Raise(nameof(ItemStats.Title));
                        }
                        finally { UIBindingDispatch.ConfigureMainThread(-1, null); }
                        // Swap to null on main thread BEFORE draining stale queued update.
                        item1.Stats = null;
                        Check.Require(controller.TitleLabel.{{labelText}} == string.Empty, "mid-path null clears");
                        Check.Require(controller.SubtitleInput.{{inputText}} == string.Empty, "mid-path null clears input");
                        Check.Require(controller.RarityLabel.{{labelText}} == string.Empty, "mid-path null clears map");
                        Check.Require(controller.ExplicitTitle.{{extraTargetProp}} == string.Empty, "mid-path null clears explicit");
                        while (queue.Count > 0) queue.Dequeue()();
                        Check.Require(controller.TitleLabel.{{labelText}} == string.Empty, "stale queued worker update dropped");

                        // Use a single matching listener to detect recursive dispatch.
                        var posts = 0;
                        UIBindingDispatch.ConfigureMainThread(Environment.CurrentManagedThreadId + 999999, cb =>
                        {
                            Check.Require(++posts == 1, "recursive inline dispatch");
                            cb();
                        });
                        try
                        {
                            sub1.Note = "worker";
                            Check.Require(posts == 1 && controller.SubNoteLabel.{{labelText}} == "sub1", "worker write skipped");
                        }
                        finally { UIBindingDispatch.ConfigureMainThread(-1, null); }
                        sub1.Note = "sub1";

                        // Recovering old object displays its latest value (mutated while detached).
                        stats1.Title = "RecoveredSword";
                        item1.Stats = stats1;
                        Check.Require(controller.TitleLabel.{{labelText}} == "[RecoveredSword]", "recovered shows latest value");

                        // Empty PropertyChangedEventArgs (null/empty name) triggers refresh per INPC contract.
                        controller.TitleLabel.{{labelText}} = "outdated";
                        stats1.Raise(null);
                        Check.Require(controller.TitleLabel.{{labelText}} == "[RecoveredSword]", "null INPC name handled");
                        controller.TitleLabel.{{labelText}} = "outdated";
                        stats1.Raise(string.Empty);
                        Check.Require(controller.TitleLabel.{{labelText}} == "[RecoveredSword]", "empty INPC name handled");

                        // Manual root on AUIView updates via NotifyPropertyChanged without OBFU109.
                        view.SetManualRoot(item1);
                        Check.Require(controller.ManualTitleLabel.{{labelText}} == "RecoveredSword", "manual root updates");

                        // [ObservableProperty] computed property root updates when its input changes.
                        view.PrimaryItem = item1;
                        view.AltItem = new ShopItem(stats2);
                        Check.Require(controller.ComputedTitleLabel.{{labelText}} == "RecoveredSword", "computed root primary");
                        view.UseAlt = true;
                        Check.Require(controller.ComputedTitleLabel.{{labelText}} == "Queued", "computed root switched");

                        // Suspend/detach releases all intermediate & leaf subscribers.
                        {{(unity ? "controller.OnDisable();" : "binding.SuspendBindings();")}}
                        Check.Require(view.Selected.ActiveSubscribers == 0 && item1.SubscriberCount == 0 &&
                            stats1.SubscriberCount == 0 && stats1.Subtitle.ActiveSubscribers == 0 &&
                            stats2.SubscriberCount == 0 && stats2.Subtitle.ActiveSubscribers == 0,
                            "all subscribers released on suspend");

                        // Re-open / refresh resumes live values.
                        stats1.Title = "AfterResume";
                        {{(unity ? "controller.OnEnable();" : "binding.RefreshBindings();")}}
                        Check.Require(controller.TitleLabel.{{labelText}} == "[AfterResume]", "resume shows latest value");

                        // Close / Detach releases everything cleanly and rejects subsequent updates.
                        {{(unity ? "controller.OnDestroy();" : "binding.Detach();")}}
                        sub1.Note = "staleNote";
                        Check.Require(controller.SubNoteLabel.{{labelText}} == "sub1", "detached subview ignored");
                        Check.Require(view.Selected.ActiveSubscribers == 0 && item1.SubscriberCount == 0 &&
                            stats1.SubscriberCount == 0 && stats1.Subtitle.ActiveSubscribers == 0,
                            "all subscribers released on detach");

                        // A control can disappear independently while its controller is still bound.
                        {{(unity ? "using var reopen = ((IGeneratedViewBinding<ShopDetailView>)controller).CreateView(null); reopen.Selected.Current = item1;" : "binding.Attach(view); binding.RefreshBindings(); var reopen = view;")}}
                        Check.Require(stats1.Subtitle.ActiveSubscribers == 1, "leaf live before control disappears");
                        {{(unity ? "controller.SubtitleInput = null;" : "controller.SubtitleInput.IsAlive = false;")}}
                        reopen.Selected.Current = null;
                        Check.Require(stats1.Subtitle.ActiveSubscribers == 0, "invalid control released leaf");
                        Check.Require(controller.TitleLabel.{{labelText}} == string.Empty && controller.SubNoteLabel.{{labelText}} == string.Empty, "root null clears");
                        {{(unity ? "controller.OnDestroy();" : "binding.Detach();")}}
                    }
                }
            }
            """;

        var compilation = BindingTestHarness.Generate(engine, source, additionalSources: new[] { SharedModels, controlsSource });
        var errors = compilation.GeneratorDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.That(errors, Is.Empty, BindingTestHarness.FormatDiagnostics(errors));
        // Meta.Tag traverses ItemMeta (value type) so exactly ONE OBFU109 warning is expected (and ManualRoot must NOT warn).
        var warnings = compilation.GeneratorDiagnostics.Where(d => d.Id == "OBFU109").ToArray();
        Assert.That(warnings.Length, Is.EqualTo(1), BindingTestHarness.FormatDiagnostics(compilation.GeneratorDiagnostics));
        Assert.That(warnings[0].GetMessage(), Does.Contain("ItemMeta.Tag").And.Contain("value type").And.Contain("RefreshBindings"));
        Assert.That(compilation.EmitResult!.Success, Is.True, BindingTestHarness.FormatDiagnostics(compilation.EmitResult.Diagnostics));
        BindingTestHarness.RunExercise(compilation, "NestedPathSample.ShopDetailController");
    }

    [Test]
    public void PlainDtoMemberWarnsOnceAndRefreshesWhenAncestorChangesOrExplicitlyRefreshed()
    {
        var source = """
            using System;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Plugins.UI;
            using ObFramework.Adapter.Unity.ViewBinding;

            public struct InpcStruct : System.ComponentModel.INotifyPropertyChanged
            {
                public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged { add { } remove { } }
                public string Name { get; set; }
            }
            public sealed class LeafDto { public string Title { get; set; } }
            public sealed class MidDto { public LeafDto Leaf { get; set; } }
            public interface IPlainView { }

            public partial class PlainHostView : AUIView
            {
                [ObservableProperty] private MidDto _mid;
                [ObservableProperty] private InpcStruct _box;
            }

            [BindView(typeof(PlainHostView), typeof(IPlainView))]
            public partial class PlainHostController : UnityEngine.MonoBehaviour, IPlainView
            {
                [UIBindData("Mid.Leaf.Title")]
                public UnityEngine.UI.Text DtoText = new UnityEngine.UI.Text();

                [UIBindData("Box.Name")]
                public UnityEngine.UI.Text StructText = new UnityEngine.UI.Text();

                public static void Run()
                {
                    var controller = new PlainHostController();
                    using var view = ((IGeneratedViewBinding<PlainHostView>)controller).CreateView(null);
                    controller.OnEnable();
                    var leaf = new LeafDto { Title = "First" };
                    view.Mid = new MidDto { Leaf = leaf };
                    if (controller.DtoText.text != "First") throw new Exception("ancestor replacement: '" + (controller.DtoText.text ?? "<null>") + "'");
                    leaf.Title = "Mutated";
                    if (controller.DtoText.text != "First") throw new Exception("plain DTO should not auto-update");
                    ((IGeneratedUIBinding)controller).RefreshBindings();
                    if (controller.DtoText.text != "Mutated") throw new Exception("explicit refresh");
                }
            }
            """;

        var compilation = BindingTestHarness.Generate("Unity", source);
        Assert.That(compilation.GeneratorDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty,
            BindingTestHarness.FormatDiagnostics(compilation.GeneratorDiagnostics));
        var warnings = compilation.GeneratorDiagnostics.Where(d => d.Id == "OBFU109").OrderBy(w => w.Location.SourceSpan.Start).ToArray();
        Assert.That(warnings.Length, Is.EqualTo(2), BindingTestHarness.FormatDiagnostics(warnings));
        Assert.That(warnings[0].GetMessage(), Does.Contain("MidDto.Leaf").And.Contain("LeafDto.Title").And.Contain("RefreshBindings"));
        Assert.That(warnings[1].GetMessage(), Does.Contain("InpcStruct.Name").And.Contain("value type").And.Contain("RefreshBindings"));
        Assert.That(compilation.EmitResult!.Success, Is.True, BindingTestHarness.FormatDiagnostics(compilation.EmitResult.Diagnostics));
        BindingTestHarness.RunExercise(compilation, "PlainHostController");
    }

    [Test]
    public void InvalidAndAmbiguousNestedPathsProduceExactDiagnostics()
    {
        var source = """
            using System;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Plugins.UI;
            using ObFramework.Adapter.Unity.ViewBinding;

            public interface IA { string Dup { get; } }
            public interface IB { string Dup { get; } }
            public interface IBoth : IA, IB { }
            public struct StructNode { public string Name { get; set; } }
            public sealed class Node
            {
                private string Secret { get; set; }
                public static string StaticVal => "s";
                public string ReadOnly { get; }
                public string InitOnly { get; init; }
                public dynamic DynamicVal { get; set; }
                public string Method() => "m";
                public IBoth Both { get; set; }
                public StructNode Data { get; set; }
                public IReadonlyBindableProperty<string> ReadOnlyBindable { get; }
                public string Writable { get; set; }
            }
            public interface IDiagView { }
            public partial class DiagView : AUIView
            {
                [ObservableProperty] private Node _item;
            }

            [BindView(typeof(DiagView), typeof(IDiagView))]
            public partial class DiagController : UnityEngine.MonoBehaviour, IDiagView
            {
                [UIBindData("")] public UnityEngine.UI.Text EmptyPath;
                [UIBindData("Item..Writable")] public UnityEngine.UI.Text DoubleDot;
                [UIBindData(".Item")] public UnityEngine.UI.Text LeadingDot;
                [UIBindData("Item.")] public UnityEngine.UI.Text TrailingDot;
                [UIBindData("Item?.Writable")] public UnityEngine.UI.Text NullCond;
                [UIBindData("Item. Writable")] public UnityEngine.UI.Text SpaceSeg;
                [UIBindData("Item.Missing")] public UnityEngine.UI.Text MissingLeaf;
                [UIBindData("Item.Secret")] public UnityEngine.UI.Text PrivateLeaf;
                [UIBindData("Item.StaticVal")] public UnityEngine.UI.Text StaticLeaf;
                [UIBindData("Item.Method")] public UnityEngine.UI.Text MethodLeaf;
                [UIBindData("Item.Both.Dup")] public UnityEngine.UI.Text AmbiguousLeaf;
                [UIBindData("Item.ReadOnly", Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField ReadOnlyWrite;
                [UIBindData("Item.InitOnly", Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField InitOnlyWrite;
                [UIBindData("Item.DynamicVal")] public UnityEngine.UI.Text DynamicLeaf;
                [UIBindData("Item.ReadOnlyBindable", Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField ReadOnlyBindableWrite;
                [UIBindData("Item.Data.Name", Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField StructWrite;
                [UIBindData("Item.Writable", Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField FirstWriter;
                [UIBindData("Item.Writable", Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField SecondWriter;
            }
            """;

        var diagnostics = BindingTestHarness.Generate("Unity", source, emit: false).GeneratorDiagnostics;
        var syntax = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(source,
            new Microsoft.CodeAnalysis.CSharp.CSharpParseOptions(Microsoft.CodeAnalysis.CSharp.LanguageVersion.CSharp9)).GetRoot();
        string? FieldFor(Diagnostic d)
        {
            var attr = syntax.FindNode(d.Location.SourceSpan) as Microsoft.CodeAnalysis.CSharp.Syntax.AttributeSyntax;
            var field = attr?.FirstAncestorOrSelf<Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax>();
            return field?.Declaration.Variables.Single().Identifier.ValueText;
        }

        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => (d.Id, FieldFor(d))).ToArray();
        Assert.That(errors, Is.EqualTo(new (string, string?)[]
        {
            ("OBFU107", "EmptyPath"),
            ("OBFU107", "DoubleDot"),
            ("OBFU107", "LeadingDot"),
            ("OBFU107", "TrailingDot"),
            ("OBFU107", "NullCond"),
            ("OBFU107", "SpaceSeg"),
            ("OBFU102", "MissingLeaf"),
            ("OBFU102", "PrivateLeaf"),
            ("OBFU102", "StaticLeaf"),
            ("OBFU102", "MethodLeaf"),
            ("OBFU108", "AmbiguousLeaf"),
            ("OBFU108", "ReadOnlyWrite"),
            ("OBFU108", "InitOnlyWrite"),
            ("OBFU108", "DynamicLeaf"),
            ("OBFU108", "ReadOnlyBindableWrite"),
            ("OBFU108", "StructWrite"),
            ("OBFU105", "SecondWriter"),
        }), BindingTestHarness.FormatDiagnostics(diagnostics));

        var warnings = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning).Select(d => (d.Id, FieldFor(d))).ToArray();
        Assert.That(warnings, Is.EqualTo(new (string, string?)[]
        {
            ("OBFU109", "FirstWriter"),
            ("OBFU109", "SecondWriter"),
        }), BindingTestHarness.FormatDiagnostics(diagnostics));
    }
}
