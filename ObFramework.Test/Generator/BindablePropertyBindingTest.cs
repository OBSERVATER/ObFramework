namespace ObFramework.Test.Generator;

/// <summary>
/// End-to-end C# 9 compilation and runtime behavior tests for direct BindableProperty bindings
/// across Unity, Godot, and UnrealSharp. Uses control doubles that record every display write and
/// source writeback to verify no echo loops, equality/SetWithoutEvent semantics, lifecycle cleanup,
/// stale callbacks, and compile-time diagnostics.
/// </summary>
[TestFixture]
public sealed class BindablePropertyBindingTest
{
    private const string SharedTrackingSource = """
        using System;
        using System.Collections.Generic;
        using ObFramework.Core;

        namespace BindableBindingSample
        {
            // Uses explicit interface implementation so generated code must talk through the
            // IBindableProperty<T>/IReadonlyBindableProperty<T> contracts rather than concrete members.
            public sealed class ExplicitBindableString : IBindableProperty<string>
            {
                private string _value;
                private event Action<string> _changed;
                public int BindCalls;
                public int UnBindCalls;
                public int SetCalls;
                public int ActiveSubscribers;
                public readonly List<Action<string>> SeenHandlers = new List<Action<string>>();

                public ExplicitBindableString(string initial) => _value = initial;

                string IReadonlyBindableProperty<string>.Value => _value;

                string IBindableProperty<string>.Value
                {
                    get => _value;
                    set
                    {
                        if (EqualityComparer<string>.Default.Equals(_value, value)) return;
                        _value = value;
                        SetCalls++;
                        _changed?.Invoke(_value);
                    }
                }

                void IBindableProperty<string>.SetWithoutEvent(string val) => _value = val;

                void IReadonlyBindableProperty<string>.Bind(Action<string> onEvent, bool trigger)
                {
                    if (onEvent == null) throw new ArgumentNullException(nameof(onEvent));
                    BindCalls++;
                    ActiveSubscribers++;
                    SeenHandlers.Add(onEvent);
                    if (trigger) onEvent(_value);
                    _changed += onEvent;
                }

                void IReadonlyBindableProperty<string>.UnBind(Action<string> onEvent)
                {
                    UnBindCalls++;
                    ActiveSubscribers--;
                    _changed -= onEvent;
                }
            }

            // Tracks explicit interface calls through IReadonlyBindableProperty<T> as well.
            public sealed class TrackingReadonlyBindable<T> : IReadonlyBindableProperty<T>
            {
                private T _value;
                private event Action<T> _changed;
                public int BindCalls;
                public int UnBindCalls;
                public int ActiveSubscribers;
                public readonly List<Action<T>> SeenHandlers = new List<Action<T>>();

                public TrackingReadonlyBindable(T value) => _value = value;

                public T Value => _value;

                public void Push(T value)
                {
                    if (EqualityComparer<T>.Default.Equals(_value, value)) return;
                    _value = value;
                    _changed?.Invoke(_value);
                }

                public void SetSilent(T value) => _value = value;

                void IReadonlyBindableProperty<T>.Bind(Action<T> onEvent, bool trigger)
                {
                    if (onEvent == null) throw new ArgumentNullException(nameof(onEvent));
                    BindCalls++;
                    ActiveSubscribers++;
                    SeenHandlers.Add(onEvent);
                    if (trigger) onEvent(_value);
                    _changed += onEvent;
                }

                void IReadonlyBindableProperty<T>.UnBind(Action<T> onEvent)
                {
                    UnBindCalls++;
                    ActiveSubscribers--;
                    _changed -= onEvent;
                }
            }

            // Clamps incoming values to [0, 100] so the generator must resync when Set normalizes.
            public sealed class ClampingBindableInt : BindableProperty<int>
            {
                public int SetCalls;
                public ClampingBindableInt(int value) : base(value) { }
                protected override void Set(int val)
                {
                    SetCalls++;
                    base.Set(val < 0 ? 0 : (val > 100 ? 100 : val));
                }
            }

            public sealed class TrackingWritableBindable<T> : IBindableProperty<T>
            {
                private T _value;
                private event Action<T> _changed;
                public int BindCalls;
                public int UnBindCalls;
                public int SetCalls;
                public int ActiveSubscribers;
                public readonly List<Action<T>> SeenHandlers = new List<Action<T>>();

                public int SetterAttempts;
                public TrackingWritableBindable(T value) => _value = value;

                public T Value
                {
                    get => _value;
                    set
                    {
                        SetterAttempts++;
                        if (BindableProperty<T>.Comparer(value, _value)) return;
                        _value = value;
                        SetCalls++;
                        _changed?.Invoke(_value);
                    }
                }

                public void SetWithoutEvent(T val) => _value = val;

                void IReadonlyBindableProperty<T>.Bind(Action<T> onEvent, bool trigger)
                {
                    if (onEvent == null) throw new ArgumentNullException(nameof(onEvent));
                    BindCalls++;
                    ActiveSubscribers++;
                    SeenHandlers.Add(onEvent);
                    if (trigger) onEvent(_value);
                    _changed += onEvent;
                }

                void IReadonlyBindableProperty<T>.UnBind(Action<T> onEvent)
                {
                    UnBindCalls++;
                    ActiveSubscribers--;
                    _changed -= onEvent;
                }
            }
        }
        """;

    [Test]
    public void UnityBindsReadonlyAndWritableBindablePropertiesWithoutEchoOrDuplicateSubscriptions()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Reflection;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Adapter.Unity.ViewBinding;
            using ObFramework.Plugins.UI;
            using ObFramework.Plugins.Unity.UI;
            using UnityEngine;

            namespace BindableBindingSample
            {
                public interface IPlayerView { }

                public interface IPlayerModel : IModel
                {
                    TrackingReadonlyBindable<string> Title { get; }
                    TrackingReadonlyBindable<int> Hp { get; }
                    TrackingWritableBindable<string> Name { get; }
                    TrackingWritableBindable<int> Level { get; }
                    TrackingWritableBindable<bool> Muted { get; }
                    TrackingWritableBindable<float> Volume { get; }
                    TrackingWritableBindable<int> Score { get; }
                    ClampingBindableInt Energy { get; }
                    ExplicitBindableString ExplicitName { get; }
                    TrackingWritableBindable<string> Optional { get; set; }
                }

                public sealed class PlayerModel : AModel, IPlayerModel
                {
                    public TrackingReadonlyBindable<string> Title { get; } = new TrackingReadonlyBindable<string>("Hero");
                    public TrackingReadonlyBindable<int> Hp { get; } = new TrackingReadonlyBindable<int>(100);
                    public TrackingWritableBindable<string> Name { get; } = new TrackingWritableBindable<string>("Alice");
                    public TrackingWritableBindable<int> Level { get; } = new TrackingWritableBindable<int>(10);
                    public TrackingWritableBindable<bool> Muted { get; } = new TrackingWritableBindable<bool>(false);
                    public TrackingWritableBindable<float> Volume { get; } = new TrackingWritableBindable<float>(0.5f);
                    public TrackingWritableBindable<int> Score { get; } = new TrackingWritableBindable<int>(2);
                    public ClampingBindableInt Energy { get; } = new ClampingBindableInt(50);
                    public ExplicitBindableString ExplicitName { get; } = new ExplicitBindableString("Init");
                    public TrackingWritableBindable<string> Optional { get; set; } = new TrackingWritableBindable<string>("Opt");
                    protected override void OnInit() { }
                }

                public sealed class PlayerArchitecture : AArchitecture<PlayerArchitecture>
                {
                    protected override void Init() => RegisterModel<IPlayerModel, PlayerModel>();
                }

                public partial class PlayerView : AUIView
                {
                    private readonly IPlayerModel _model;
                    public PlayerView(IPlayerModel model) => _model = model;

                    public IReadonlyBindableProperty<string> Title => _model.Title;
                    public IReadonlyBindableProperty<int> Hp => _model.Hp;
                    public IBindableProperty<string> Name => _model.Name;
                    public IBindableProperty<int> Level => _model.Level;
                    public IBindableProperty<bool> Muted => _model.Muted;
                    public IBindableProperty<float> Volume => _model.Volume;
                    public IBindableProperty<int> Score => _model.Score;
                    public ClampingBindableInt Energy => _model.Energy;
                    public ExplicitBindableString ExplicitName => _model.ExplicitName;
                    public IBindableProperty<string> Optional => _model.Optional;
                    [ObservableProperty] private IBindableProperty<string> _dynamicText;

                    public void NotifyOptionalSwapped() => NotifyPropertyChanged(nameof(Optional));
                }

                [BindView(typeof(PlayerView), typeof(IPlayerView))]
                public partial class PlayerController : MonoBehaviour, IPlayerView
                {
                    [UIBindData(nameof(PlayerView.Title))] public UnityEngine.UI.Text TitleText;
                    [UIBindData(nameof(PlayerView.Hp), Format = "HP: {0}")] public UnityEngine.UI.Text HpText;
                    [UIBindData(nameof(PlayerView.Name))] public UnityEngine.UI.Text NameEchoLabel;
                    [UIBindData(nameof(PlayerView.Name), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField NameInput;
                    [UIBindData(nameof(PlayerView.Level), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField LevelInput;
                    [UIBindData(nameof(PlayerView.Muted), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.Toggle MutedToggle;
                    [UIBindData(nameof(PlayerView.Volume), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.Slider VolumeSlider;
                    [UIBindData(nameof(PlayerView.Score), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.Slider ScoreSlider;
                    [UIBindData(nameof(PlayerView.Energy), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField EnergyInput;
                    [UIBindData(nameof(PlayerView.ExplicitName), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField ExplicitInput;
                    [UIBindData(nameof(PlayerView.Optional), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField OptionalInput;
                    [UIBindData(nameof(PlayerView.DynamicText), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField DynamicInput;
                }

                public static class Exercise
                {
                    private static void Require(bool condition, string message)
                    {
                        if (!condition) throw new InvalidOperationException(message);
                    }

                    public static void Run()
                    {
                        var architecture = PlayerArchitecture.Interface;
                        var prevComparer = BindableProperty<string>.Comparer;
                        try
                        {
                            var model = architecture.GetModel<IPlayerModel>();
                            var firstDynamic = new TrackingWritableBindable<string>("D1");
                            var secondDynamic = new TrackingWritableBindable<string>("D2");

                            var controller = new PlayerController
                            {
                                TitleText = new UnityEngine.UI.Text(),
                                HpText = new UnityEngine.UI.Text(),
                                NameEchoLabel = new UnityEngine.UI.Text(),
                                NameInput = new UnityEngine.UI.InputField(),
                                LevelInput = new UnityEngine.UI.InputField(),
                                MutedToggle = new UnityEngine.UI.Toggle(),
                                VolumeSlider = new UnityEngine.UI.Slider(),
                                ScoreSlider = new UnityEngine.UI.Slider(),
                                EnergyInput = new UnityEngine.UI.InputField(),
                                ExplicitInput = new UnityEngine.UI.InputField(),
                                OptionalInput = new UnityEngine.UI.InputField(),
                                DynamicInput = new UnityEngine.UI.InputField(),
                            };

                            var factory = (IGeneratedViewBinding<IController>)controller;
                            PlayerView replacement = null;
                            controller.NameInput.onValueChanged.AddListener(value =>
                            {
                                if (value == "handoff") replacement = (PlayerView)factory.CreateView(architecture);
                            });
                            var view = (PlayerView)factory.CreateView(architecture);
                            ((ICanSetArchitecture)view).SetArchitecture(architecture);

                            // 1. Initialization
                            Require(controller.TitleText.text == "Hero", "readonly string initial value");
                            Require(controller.HpText.text == "HP: 100", "readonly formatted int initial value");
                            Require(controller.NameInput.text == "Alice" && controller.NameEchoLabel.text == "Alice", "writable string initial value");
                            Require(controller.LevelInput.text == "10", "writable int initial value");
                            Require(!controller.MutedToggle.isOn, "writable bool initial value");
                            Require(Math.Abs(controller.VolumeSlider.value - 0.5f) < 0.0001f, "writable float initial value");
                            Require(Math.Abs(controller.ScoreSlider.value - 2f) < 0.0001f, "writable rounded int slider initial value");
                            Require(controller.EnergyInput.text == "50", "clamping bindable initial value");
                            Require(controller.ExplicitInput.text == "Init", "explicit interface bindable initial value");
                            Require(controller.DynamicInput.text == "", "null bindable source displays empty string");
                            Require(model.Name.SetCalls == 0, "initial display refresh must not write back to source");
                            Require(model.Title.ActiveSubscribers == 1, "readonly property subscribed once");
                            Require(model.Name.ActiveSubscribers == 2, "two controls share same source with one subscription each");

                            // 2. OneWay notification
                            model.Title.Push("Champion");
                            model.Hp.Push(85);
                            Require(controller.TitleText.text == "Champion", "readonly notification updates Text");
                            Require(controller.HpText.text == "HP: 85", "readonly formatted notification updates Text");

                            // 3. TwoWay writeback without echo
                            controller.NameInput.text = "Bob";
                            Require(model.Name.Value == "Bob" && model.Name.SetCalls == 1, "InputField writes back exactly once");
                            Require(controller.NameEchoLabel.text == "Bob", "sibling OneWay label updates from same BindableProperty");

                            // Leading-zero input parses to int without overwriting the input text.
                            controller.LevelInput.text = "042";
                            Require(model.Level.Value == 42 && model.Level.SetCalls == 1, "parsed int writeback");
                            Require(controller.LevelInput.text == "042", "no echo overwrite of valid user text");
                            controller.LevelInput.text = "abc";
                            Require(model.Level.Value == 42 && model.Level.SetCalls == 1, "invalid text preserves business value");

                            controller.MutedToggle.isOn = true;
                            Require(model.Muted.Value && model.Muted.SetCalls == 1, "Toggle writes back");
                            controller.VolumeSlider.value = 0.25f;
                            Require(Math.Abs(model.Volume.Value - 0.25f) < 0.0001f && model.Volume.SetCalls == 1, "Slider writes back float");
                            controller.ScoreSlider.value = 2.6f;
                            Require(model.Score.Value == 3 && model.Score.SetCalls == 1, "Slider rounds float to int");
                            Require(Math.Abs(controller.ScoreSlider.value - 2.6f) < 0.0001f, "Slider does not echo rounded int back during user drag");

                            // Clamping normalizes value and resyncs without looping.
                            controller.EnergyInput.text = "150";
                            Require(model.Energy.Value == 100 && model.Energy.SetCalls == 1, "clamping writeback happens once");
                            Require(controller.EnergyInput.text == "100", "clamped value resyncs control");

                            // Explicit interface implementation writeback.
                            controller.ExplicitInput.text = "Explicit";
                            Require(((IBindableProperty<string>)model.ExplicitName).Value == "Explicit" && model.ExplicitName.SetCalls == 1, "explicit interface writeback");

                            // 4. Custom comparer and SetWithoutEvent + explicit refresh
                            BindableProperty<string>.Comparer = StringComparer.OrdinalIgnoreCase.Equals;
                            model.Name.Value = "BOB";
                            Require(model.Name.SetCalls == 1, "equal value under custom comparer does not write or notify");
                            BindableProperty<string>.Comparer = prevComparer;

                            model.Name.SetWithoutEvent("Silent");
                            model.Title.SetSilent("SilentTitle");
                            Require(controller.NameInput.text == "Bob", "SetWithoutEvent does not update control automatically");
                            Require(controller.TitleText.text == "Champion", "silent update does not push notification");
                            GeneratedViewBinding.Refresh(controller);
                            Require(controller.NameInput.text == "Silent" && controller.NameEchoLabel.text == "Silent", "explicit refresh reads SetWithoutEvent value");
                            Require(controller.TitleText.text == "SilentTitle", "explicit refresh reads latest readonly value");
                            Require(model.Name.BindCalls == 2 && model.Title.BindCalls == 1, "explicit refresh does not resubscribe");

                            // 5. Swapping BindableProperty instances (ObservableProperty + NotifyPropertyChanged)
                            view.DynamicText = firstDynamic;
                            Require(controller.DynamicInput.text == "D1" && firstDynamic.ActiveSubscribers == 1, "dynamic bindable attaches on swap");
                            view.DynamicText = secondDynamic;
                            Require(firstDynamic.ActiveSubscribers == 0 && secondDynamic.ActiveSubscribers == 1, "old dynamic bindable unsubscribes");
                            firstDynamic.Value = "Stale";
                            Require(controller.DynamicInput.text == "D2", "stale dynamic bindable ignored");

                            var oldOptional = model.Optional;
                            var newOptional = new TrackingWritableBindable<string>("NewOpt");
                            model.Optional = newOptional;
                            view.NotifyOptionalSwapped();
                            Require(oldOptional.ActiveSubscribers == 0 && newOptional.ActiveSubscribers == 1, "NotifyPropertyChanged rebinds BindableProperty");
                            Require(controller.OptionalInput.text == "NewOpt", "swapped BindableProperty refreshes immediately");
                            oldOptional.Value = "IgnoredOld";
                            Require(controller.OptionalInput.text == "NewOpt", "old optional instance ignored");

                            // 6. Null source clears control and ignores user input safely
                            model.Optional = null;
                            GeneratedViewBinding.Refresh(controller);
                            Require(newOptional.ActiveSubscribers == 0, "null source unbinds old instance");
                            Require(controller.OptionalInput.text == "", "null source clears InputField");
                            controller.OptionalInput.text = "Dropped";
                            model.Optional = newOptional;
                            GeneratedViewBinding.Refresh(controller);
                            Require(controller.OptionalInput.text == "NewOpt", "null input did not corrupt restored source");

                            // 7. Suspend/Resume/Reopen cycles keep cached handler and single writeback
                            var disable = typeof(PlayerController).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic)!;
                            var enable = typeof(PlayerController).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic)!;
                            var destroy = typeof(PlayerController).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;

                            var nameBeforeCycles = model.Name.SetCalls;
                            for (var i = 0; i < 3; i++)
                            {
                                disable.Invoke(controller, null);
                                Require(model.Name.ActiveSubscribers == 0 && model.Title.ActiveSubscribers == 0, "OnDisable unbinds all BindableProperties");
                                model.Name.Value = "Cycle" + i;
                                model.Title.Push("Title" + i);
                                Require(controller.NameInput.text == (i == 0 ? "Silent" : "Cycle" + (i - 1)), "disabled control ignores updates");
                                controller.NameInput.text = "IgnoredInput" + i;
                                enable.Invoke(controller, null);
                                Require(controller.NameInput.text == "Cycle" + i && controller.TitleText.text == "Title" + i, "OnEnable syncs latest value");
                                Require(model.Name.ActiveSubscribers == 2 && model.Title.ActiveSubscribers == 1, "OnEnable resubscribes once");
                            }
                            Require(model.Name.SetCalls == nameBeforeCycles + 3, "only business writes occurred while disabled");
                            var displayed = controller.TitleText.text;
                            model.Title.SetSilent("hidden");
                            model.Title.SeenHandlers[0]("late");
                            Require(controller.TitleText.text == displayed, "expired subscription cannot reveal a silent update");
                            var attempts = model.Name.SetterAttempts;
                            controller.NameInput.text = "AfterReopen";
                            Require(model.Name.SetterAttempts == attempts + 1, "only one setter invocation per edit");
                            Require(model.Name.SetCalls == nameBeforeCycles + 4, "repeated reopen produces exactly one writeback per input");

                            // 8. Background dispatch & stale cycle drop
                            var queued = new Queue<Action>();
                            UIBindingDispatch.ConfigureMainThread(Environment.CurrentManagedThreadId + 1_000_000, queued.Enqueue);
                            try
                            {
                                model.Title.Push("QueuedStale");
                                Require(queued.Count == 1 && controller.TitleText.text == "Title2", "off-thread update is queued");
                                disable.Invoke(controller, null);
                                enable.Invoke(controller, null);
                                model.Title.Push("AfterResume"); // queued as well
                                UIBindingDispatch.ConfigureMainThread(Environment.CurrentManagedThreadId, queued.Enqueue);
                                while (queued.Count > 0) queued.Dequeue()();
                                Require(controller.TitleText.text == "AfterResume", "resume syncs and stale callback is dropped");
                            }
                            finally
                            {
                                UIBindingDispatch.ConfigureMainThread(-1, null);
                            }

                            // A scheduler without a UI context may invoke the callback inline.
                            var posts = 0;
                            UIBindingDispatch.ConfigureMainThread(Environment.CurrentManagedThreadId + 1_000_000, callback =>
                            {
                                Require(++posts == 1, "inline fallback must not repost recursively");
                                callback();
                            });
                            try
                            {
                                newOptional.SetWithoutEvent("pending");
                                view.NotifyOptionalSwapped();
                                Require(posts == 1 && controller.OptionalInput.text == "NewOpt", "no native writes on worker");
                            }
                            finally
                            {
                                UIBindingDispatch.ConfigureMainThread(-1, null);
                            }
                            view.NotifyOptionalSwapped();
                            Require(controller.OptionalInput.text == "pending", "main thread can refresh after fallback");

                            controller.NameInput.text = "handoff";
                            Require(replacement != null && model.Name.Value == "AfterReopen", "old input cannot write after CreateView");
                            Require(secondDynamic.ActiveSubscribers == 0, "CreateView releases the previous source");
                            replacement.DynamicText = firstDynamic;
                            Require(controller.DynamicInput.text == firstDynamic.Value, "replacement receives property notifications");
                            view.DynamicText = new TrackingWritableBindable<string>("old view");
                            Require(controller.DynamicInput.text == firstDynamic.Value, "previous view is detached");

                            // 9. Destroy releases all subscriptions and cannot be undone by another refresh.
                            destroy.Invoke(controller, null);
                            GeneratedViewBinding.Refresh(controller);
                            Require(firstDynamic.ActiveSubscribers == 0, "destroyed binding stays detached");
                            Require(model.Name.ActiveSubscribers == 0 && model.Title.ActiveSubscribers == 0 &&
                                    secondDynamic.ActiveSubscribers == 0 && newOptional.ActiveSubscribers == 0 &&
                                    model.ExplicitName.ActiveSubscribers == 0,
                                "OnDestroy releases every BindableProperty subscription");
                            model.Name.Value = "AfterDestroy";
                            controller.NameInput.text = "DeadInput";
                            Require(model.Name.Value == "AfterDestroy", "destroyed controller ignores input");
                            Require(controller.NameEchoLabel.text == "AfterReopen", "destroyed controller ignores updates");
                        }
                        finally
                        {
                            BindableProperty<string>.Comparer = prevComparer;
                            UIBindingDispatch.ConfigureMainThread(-1, null);
                            architecture.Deinit();
                        }
                    }
                }
            }
            """;

        BindingTestHarness.Run("Unity", source, "BindableBindingSample.Exercise", SharedTrackingSource);
    }

    [TestCase("Godot")]
    [TestCase("UnrealSharp")]
    public void PortableEnginesVerifyEchoFreeWritebackRebindAndRepeatedReopen(string engine)
    {
        var controls = new PortableControls(engine);

        string source = $$"""
            using System;
            using System.Collections.Generic;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Plugins.UI;
            using ObFramework.Plugins.UI.Controls;
            using {{controls.Native}};

            namespace BindableBindingSample
            {
                public interface IPortableWindow { }

                public sealed class PortableModel : AModel
                {
                    public readonly TrackingReadonlyBindable<string> Title = new TrackingReadonlyBindable<string>("Shop");
                    public readonly TrackingWritableBindable<string> Name = new TrackingWritableBindable<string>("Alice");
                    public readonly TrackingWritableBindable<int> Count = new TrackingWritableBindable<int>(5);
                    public readonly TrackingWritableBindable<bool> Flag = new TrackingWritableBindable<bool>(true);
                    public readonly TrackingWritableBindable<float> Volume = new TrackingWritableBindable<float>(0.4f);
                    public readonly ExplicitBindableString ExplicitField = new ExplicitBindableString("E0");
                    public IBindableProperty<string> NullableSource;
                    protected override void OnInit() { }
                }

                public partial class PortableView : AUIView
                {
                    public readonly PortableModel Model;
                    public PortableView(PortableModel model) => Model = model;

                    public IReadonlyBindableProperty<string> Title => Model.Title;
                    public IBindableProperty<string> Name => Model.Name;
                    public IBindableProperty<int> Count => Model.Count;
                    public IBindableProperty<bool> Flag => Model.Flag;
                    public IBindableProperty<float> Volume => Model.Volume;
                    public IBindableProperty<string> ExplicitField => Model.ExplicitField;
                    public IBindableProperty<string> NullableSource => Model.NullableSource;
                }

                [BindView(typeof(PortableView), typeof(IPortableWindow))]
                public partial class PortableWindow : {{controls.Node}}, IPortableWindow
                {
                    [UIBindData(nameof(PortableView.Title))] public {{controls.Label}} TitleLabel = new();
                    [UIBindData(nameof(PortableView.Name))] public {{controls.Label}} NameEchoLabel = new();
                    [UIBindData(nameof(PortableView.Name), Mode = UIBindMode.TwoWay)] public {{controls.Input}} NameInput = new();
                    [UIBindData(nameof(PortableView.Count), Mode = UIBindMode.TwoWay)] public {{controls.Input}} CountInput = new();
                    [UIBindData(nameof(PortableView.Flag), Mode = UIBindMode.TwoWay)] public {{controls.Toggle}} FlagToggle = new();
                    [UIBindData(nameof(PortableView.Volume), Mode = UIBindMode.TwoWay)] public {{controls.Slider}} VolumeSlider = new();
                    [UIBindData(nameof(PortableView.ExplicitField), Mode = UIBindMode.TwoWay)] public {{controls.Input}} ExplicitInput = new();
                    [UIBindData(nameof(PortableView.NullableSource), Mode = UIBindMode.TwoWay)] public {{controls.Input}} NullableInput = new();
                }

                public static class Exercise
                {
                    private static void Require(bool condition, string message)
                    {
                        if (!condition) throw new InvalidOperationException(message);
                    }

                    public static void Run()
                    {
                        var firstModel = new PortableModel();
                        var secondModel = new PortableModel();
                        secondModel.Title.Push("SecondShop");
                        secondModel.Name.Value = "Zoe";
                        secondModel.Name.SetCalls = 0;

                        var firstView = new PortableView(firstModel);
                        var secondView = new PortableView(secondModel);
                        var window = new PortableWindow();
                        var bindings = (IGeneratedUIBinding)window;

                        var prevComparer = BindableProperty<string>.Comparer;
                        try
                        {
                            window.NameInput.TextChanged += value =>
                            {
                                if (value != "handoff") return;
                                bindings.Attach(secondView);
                                bindings.RefreshBindings();
                            };
                            bindings.Attach(firstView);
                            bindings.RefreshBindings();

                            // Initialization
                            Require(window.TitleLabel.Text == "Shop" && window.TitleLabel.SetCalls == 1, "initial readonly label write");
                            Require(window.NameInput.Text == "Alice" && window.NameInput.SetCalls == 1, "initial input write");
                            Require(window.NameEchoLabel.Text == "Alice" && window.NameEchoLabel.SetCalls == 1, "initial echo label write");
                            Require(window.CountInput.Text == "5", "initial int input write");
                            Require(window.FlagToggle.Value && window.FlagToggle.SetCalls == 1, "initial toggle write");
                            Require(Math.Abs(window.VolumeSlider.Value - 0.4f) < 0.0001f && window.VolumeSlider.SetCalls == 1, "initial slider write");
                            Require(window.ExplicitInput.Text == "E0", "initial explicit interface write");
                            Require(window.NullableInput.Text == "", "initial null source clears control");
                            Require(firstModel.Name.SetCalls == 0, "initialization must not write back to source");

                            // TwoWay input writes back once with ZERO echo SetValue calls to the input itself!
                            window.NameInput.SimulateInput("Bob");
                            Require(firstModel.Name.Value == "Bob" && firstModel.Name.SetCalls == 1, "one writeback to writable source");
                            Require(window.NameInput.SetCalls == 1, "ZERO echo SetValue calls back to editing control");
                            Require(window.NameEchoLabel.Text == "Bob" && window.NameEchoLabel.SetCalls == 2, "sibling OneWay label still refreshes");

                            // Leading zero preserves raw user input with zero echo.
                            var countSetCallsBefore = window.CountInput.SetCalls;
                            window.CountInput.SimulateInput("042");
                            Require(firstModel.Count.Value == 42 && firstModel.Count.SetCalls == 1, "int parsed writeback");
                            Require(window.CountInput.Text == "042" && window.CountInput.SetCalls == countSetCallsBefore, "zero echo on leading-zero int input");
                            window.CountInput.SimulateInput("bad");
                            Require(firstModel.Count.Value == 42 && firstModel.Count.SetCalls == 1, "invalid text preserves business value");

                            // Toggle and Slider zero-echo writeback
                            window.FlagToggle.SimulateToggle(false);
                            Require(!firstModel.Flag.Value && firstModel.Flag.SetCalls == 1 && window.FlagToggle.SetCalls == 1, "toggle writeback without echo");
                            window.VolumeSlider.SimulateDrag(0.8f);
                            Require(Math.Abs(firstModel.Volume.Value - 0.8f) < 0.0001f && firstModel.Volume.SetCalls == 1 && window.VolumeSlider.SetCalls == 1, "slider writeback without echo");

                            // Explicit interface implementation writeback without echo
                            window.ExplicitInput.SimulateInput("E1");
                            Require(((IBindableProperty<string>)firstModel.ExplicitField).Value == "E1" &&
                                    firstModel.ExplicitField.SetCalls == 1 && window.ExplicitInput.SetCalls == 1,
                                "explicit interface writeback without echo");

                            // Equality & SetWithoutEvent + explicit refresh
                            firstModel.Name.Value = "Bob";
                            Require(window.NameEchoLabel.SetCalls == 2, "equal assignment produces zero notifications");
                            BindableProperty<string>.Comparer = StringComparer.OrdinalIgnoreCase.Equals;
                            firstModel.Name.Value = "BOB";
                            Require(window.NameEchoLabel.SetCalls == 2 && firstModel.Name.SetCalls == 1, "custom comparer preserved");
                            BindableProperty<string>.Comparer = prevComparer;

                            firstModel.Name.SetWithoutEvent("Silent");
                            Require(window.NameInput.Text == "Bob", "SetWithoutEvent does not push");
                            bindings.RefreshBindings();
                            Require(window.NameInput.Text == "Silent" && window.NameEchoLabel.Text == "Silent", "explicit refresh reads latest value");
                            Require(firstModel.Name.BindCalls == 2, "explicit refresh does not duplicate BindableProperty subscriptions");

                            // Repeated suspend/resume (reopen) cycles: cached delegate & single writeback
                            var baseSetCalls = firstModel.Name.SetCalls;
                            for (var i = 0; i < 3; i++)
                            {
                                bindings.SuspendBindings();
                                Require(firstModel.Name.ActiveSubscribers == 0 && firstModel.Title.ActiveSubscribers == 0, "suspend unbinds");
                                firstModel.Name.Value = "Paused" + i;
                                window.NameInput.SimulateInput("Ignored" + i);
                                bindings.RefreshBindings();
                                Require(window.NameInput.Text == "Paused" + i, "resume syncs latest value");
                                Require(firstModel.Name.ActiveSubscribers == 2 && firstModel.Title.ActiveSubscribers == 1, "resume binds once");
                            }
                            Require(firstModel.Name.SetCalls == baseSetCalls + 3, "suspended input did not write back");
                            var displayed = window.TitleLabel.Text;
                            firstModel.Title.SetSilent("hidden");
                            firstModel.Title.SeenHandlers[0]("late");
                            Require(window.TitleLabel.Text == displayed, "expired subscription cannot reveal a silent update");
                            var attempts = firstModel.Name.SetterAttempts;
                            window.NameInput.SimulateInput("Once");
                            Require(firstModel.Name.SetterAttempts == attempts + 1, "only one setter invocation per edit");
                            Require(firstModel.Name.SetCalls == baseSetCalls + 4, "single writeback after repeated reopen");

                            // Direct rebind via Attach(secondView) without prior Detach must release old subscriptions
                            bindings.Attach(secondView);
                            Require(firstModel.Name.ActiveSubscribers == 0 && firstModel.Title.ActiveSubscribers == 0 &&
                                    firstModel.ExplicitField.ActiveSubscribers == 0,
                                "Attach(newView) must release old view subscriptions");
                            bindings.RefreshBindings();
                            Require(window.TitleLabel.Text == "SecondShop" && window.NameInput.Text == "Zoe", "rebind refreshes from second view");
                            firstModel.Name.Value = "OldLeak";
                            Require(window.NameInput.Text == "Zoe", "old view changes ignored after rebind");
                            window.NameInput.SimulateInput("NewWrite");
                            Require(secondModel.Name.Value == "NewWrite" && firstModel.Name.Value == "OldLeak", "writeback targets only rebound view");

                            // Background dispatch & stale cycle invalidation
                            var queue = new Queue<Action>();
                            UIBindingDispatch.ConfigureMainThread(Environment.CurrentManagedThreadId + 1_000_000, queue.Enqueue);
                            try
                            {
                                secondModel.Title.Push("StaleBG");
                                Require(queue.Count == 1 && window.TitleLabel.Text == "SecondShop", "background update queued");
                                bindings.SuspendBindings();
                                bindings.RefreshBindings();
                                secondModel.Title.Push("FreshBG");
                                UIBindingDispatch.ConfigureMainThread(Environment.CurrentManagedThreadId, queue.Enqueue);
                                while (queue.Count > 0) queue.Dequeue()();
                                Require(window.TitleLabel.Text == "FreshBG", "stale background callback ignored and fresh applied");
                            }
                            finally
                            {
                                UIBindingDispatch.ConfigureMainThread(-1, null);
                            }

                            // Only the original edit may be suppressed, not subsequent business changes.
                            bool once = true;
                            Action<string> reenter = value =>
                            {
                                if (!once || value != "edit") return;
                                once = false;
                                secondModel.Name.Value = "intermediate";
                                secondModel.Name.Value = value;
                            };
                            ((IBindableProperty<string>)secondModel.Name).Bind(reenter);
                            window.NameInput.SimulateInput("edit");
                            ((IBindableProperty<string>)secondModel.Name).UnBind(reenter);
                            Require(window.NameInput.Text == "edit" && window.NameEchoLabel.Text == "edit", "reentrant writeback");
                            window.NameInput.SimulateInput("NewWrite");

                            bindings.Attach(firstView);
                            bindings.RefreshBindings();
                            window.NameInput.SimulateInput("handoff");
                            Require(secondModel.Name.Value == "NewWrite" && window.NameInput.Text == "NewWrite",
                                "input delivered during rebind cannot write to the replacement View");

                            // Detach releases everything
                            bindings.Detach();
                            Require(secondModel.Name.ActiveSubscribers == 0 && secondModel.Title.ActiveSubscribers == 0, "Detach releases all subscriptions");
                            secondModel.Name.Value = "AfterDetach";
                            window.NameInput.SimulateInput("IgnoredAfterDetach");
                            Require(secondModel.Name.Value == "AfterDetach" && window.NameEchoLabel.Text == "NewWrite",
                                "detached window ignores both sides");
                        }
                        finally
                        {
                            BindableProperty<string>.Comparer = prevComparer;
                            UIBindingDispatch.ConfigureMainThread(-1, null);
                        }
                    }
                }
            }
            """;

        BindingTestHarness.Run(engine, source, "BindableBindingSample.Exercise", SharedTrackingSource, controls.Source);
    }

    [TestCase("[UIBindData(nameof(DiagView.ReadonlyText), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField Input;", "OBFU108")]
    [TestCase("[UIBindData(nameof(DiagView.ReadonlyBool), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.Toggle Toggle;", "OBFU108")]
    [TestCase("[UIBindData(nameof(DiagView.ReadonlyFloat), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.Slider Slider;", "OBFU108")]
    [TestCase("[UIBindData(nameof(DiagView.ReadonlyFieldProp), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField Input;", "OBFU108")]
    [TestCase("[UIBindData(nameof(DiagView.ReadonlyPlainField), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField Input;", "OBFU108")]
    [TestCase("[UIBindData(nameof(DiagView.ReadonlyText), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.Text Text;", "OBFU103")]
    [TestCase("[UIBindData(nameof(DiagView.WritableText))] public UnityEngine.UI.Toggle Toggle;", "OBFU104")]
    [TestCase("[UIBindData(nameof(DiagView.WritableText))] public UnityEngine.UI.Slider Slider;", "OBFU104")]
    [TestCase("[UIBindData(nameof(DiagView.WritableBool), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField Input;", "OBFU104")]
    [TestCase("[UIBindData(nameof(DiagView.AmbiguousProp))] public UnityEngine.UI.Text Text;", "OBFU108")]
    [TestCase("[UIBindData(nameof(DiagView.WritableText), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField First;\n[UIBindData(nameof(DiagView.WritableText), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField Second;", "OBFU105")]
    public void InvalidBindableDeclarationsReportExpectedDiagnostic(string fields, string expectedId)
    {
        string source = $$"""
            using System;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Adapter.Unity.ViewBinding;
            using ObFramework.Plugins.UI;
            using UnityEngine;

            namespace BindableDiagnostics
            {
                public interface IDiagView { }

                public sealed class AmbiguousBindable : IReadonlyBindableProperty<int>, IReadonlyBindableProperty<string>
                {
                    int IReadonlyBindableProperty<int>.Value => 0;
                    string IReadonlyBindableProperty<string>.Value => "";
                    void IReadonlyBindableProperty<int>.Bind(Action<int> onEvent, bool trigger) { }
                    void IReadonlyBindableProperty<int>.UnBind(Action<int> onEvent) { }
                    void IReadonlyBindableProperty<string>.Bind(Action<string> onEvent, bool trigger) { }
                    void IReadonlyBindableProperty<string>.UnBind(Action<string> onEvent) { }
                }

                public partial class DiagView : AUIView
                {
                    public IReadonlyBindableProperty<string> ReadonlyText { get; } = new BindableProperty<string>("");
                    public IReadonlyBindableProperty<bool> ReadonlyBool { get; } = new BindableProperty<bool>(false);
                    public IReadonlyBindableProperty<float> ReadonlyFloat { get; } = new BindableProperty<float>(0f);
                    public readonly IReadonlyBindableProperty<string> ReadonlyFieldProp = new BindableProperty<string>("");
                    public readonly string ReadonlyPlainField = "";
                    public IBindableProperty<string> WritableText { get; } = new BindableProperty<string>("");
                    public IBindableProperty<bool> WritableBool { get; } = new BindableProperty<bool>(false);
                    public AmbiguousBindable AmbiguousProp { get; } = new AmbiguousBindable();
                }

                [BindView(typeof(DiagView), typeof(IDiagView))]
                public partial class DiagController : MonoBehaviour, IDiagView
                {
                    {{fields}}
                }
            }
            """;

        var error = BindingTestHarness.AssertError("Unity", source, expectedId, "UIBindData(");
        Assert.That(error.Location.SourceSpan.Start, Is.EqualTo(source.LastIndexOf("UIBindData(", StringComparison.Ordinal)));
    }

    [TestCase("Godot")]
    [TestCase("UnrealSharp")]
    public void PortableEnginesRejectTwoWayBindingOnReadonlyBindableProperty(string engine)
    {
        var controls = new PortableControls(engine);

        string source = $$"""
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Plugins.UI;
            using ObFramework.Plugins.UI.Controls;
            namespace {{controls.Native}}
            {
                public class {{controls.Node}} { }
                public class {{controls.Input}} { }
            }
            public interface IReadonlyWin { }
            public partial class ReadonlyView : AUIView
            {
                public IReadonlyBindableProperty<string> Title { get; } = new BindableProperty<string>("Hi");
            }
            [BindView(typeof(ReadonlyView), typeof(IReadonlyWin))]
            public partial class ReadonlyWin : {{controls.Native}}.{{controls.Node}}, IReadonlyWin
            {
                [UIBindData(nameof(ReadonlyView.Title), Mode = UIBindMode.TwoWay)] public {{controls.Native}}.{{controls.Input}} Input;
            }
            """;

        var error = BindingTestHarness.AssertError(engine, source, "OBFU108", "UIBindData(nameof(ReadonlyView.Title)");
        Assert.That(error.GetMessage(), Does.Contain("read-only BindableProperty"));
    }
}
