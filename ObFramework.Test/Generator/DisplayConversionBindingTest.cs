namespace ObFramework.Test.Generator;

[TestFixture]
public class DisplayConversionBindingTest
{
    [Test]
    public void UnityFormatInvertBoolAndEnumMappingsExecuteInCSharp9()
    {
        BindingTestHarness.Run("Unity", """
            using System;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Adapter.Unity.ViewBinding;
            using ObFramework.Plugins.UI;

            public enum Rarity : sbyte
            {
                Trash = -1,
                Common = 0,
                Rare = 1,
                Epic = 2,
                Unknown = 99,
            }

            public struct TestColor : IEquatable<TestColor>
            {
                public byte R, G, B;
                public TestColor(byte r, byte g, byte b) { R = r; G = g; B = b; }
                public bool Equals(TestColor other) => R == other.R && G == other.G && B == other.B;
                public override bool Equals(object obj) => obj is TestColor c && Equals(c);
                public override int GetHashCode() => (R << 16) | (G << 8) | B;
            }

            public interface IStatsView { }

            public sealed class ColorWidget : UnityEngine.MonoBehaviour
            {
                private TestColor _color;
                public int ColorWrites;
                public TestColor color
                {
                    get => _color;
                    set { ColorWrites++; _color = value; }
                }
                public object Tag { get; set; }
                public bool interactable { get; set; }
            }

            public static class StyleHelpers
            {
                public static TestColor RarityColor(Rarity rarity) => rarity switch
                {
                    Rarity.Rare => new TestColor(0, 128, 255),
                    Rarity.Epic => new TestColor(180, 0, 255),
                    _ => new TestColor(200, 200, 200),
                };
            }

            public partial class StatsView : AUIView
            {
                [ObservableProperty] private int _level = 1;
                [ObservableProperty] private bool _isLocked = true;
                [ObservableProperty] private bool? _online = null;
                [ObservableProperty] private Rarity _rarity = Rarity.Common;
                [ObservableProperty] private Rarity? _bonusRarity = null;
                public BindableProperty<bool> Muted { get; } = new BindableProperty<bool>(false);
            }

            [BindView(typeof(StatsView), typeof(IStatsView))]
            public partial class StatsWindow : UnityEngine.MonoBehaviour, IStatsView
            {
                private static string[] AsArray(int value) => new[] { value.ToString() };

                [UIBindData(nameof(StatsView.Level), Converter = nameof(AsArray), Format = "{0}")]
                public UnityEngine.UI.Text ArrayText = new UnityEngine.UI.Text();

                [UIBindData(nameof(StatsView.Rarity), Target = nameof(ColorWidget.Tag), Map = new object[] { Rarity.Common, (byte)7 })]
                public ColorWidget RarityTag = new ColorWidget();

                [UIBindData(nameof(StatsView.Level), Format = "Lv.{0}")]
                public UnityEngine.UI.Text LevelText = new UnityEngine.UI.Text();

                [UIBindData(nameof(StatsView.IsLocked), Invert = true)]
                public UnityEngine.UI.Toggle UnlockedToggle = new UnityEngine.UI.Toggle();

                [UIBindData(nameof(StatsView.IsLocked), Invert = true, Target = "interactable")]
                public ColorWidget ActionButton = new ColorWidget();

                [UIBindData(nameof(StatsView.IsLocked), Invert = true, Format = "Ready={0}")]
                public UnityEngine.UI.Text ReadyText = new UnityEngine.UI.Text();

                [UIBindData(nameof(StatsView.IsLocked), TrueValue = "LOCKED", FalseValue = "OPEN")]
                public UnityEngine.UI.Text LockStatus = new UnityEngine.UI.Text();

                [UIBindData(nameof(StatsView.IsLocked), TrueValue = "WARN")]
                public UnityEngine.UI.Text WarnOnly = new UnityEngine.UI.Text();

                [UIBindData(nameof(StatsView.IsLocked), Invert = true, TrueValue = "GO", FalseValue = "WAIT", Format = "[{0}]")]
                public UnityEngine.UI.Text InvertedBoolMap = new UnityEngine.UI.Text();

                [UIBindData(nameof(StatsView.Online), TrueValue = "Online", FalseValue = "Offline", DefaultValue = "N/A")]
                public UnityEngine.UI.Text OnlineText = new UnityEngine.UI.Text();

                [UIBindData(nameof(StatsView.Online), TrueValue = "Online", FalseValue = "Offline")]
                public UnityEngine.UI.Text OnlineDefaultEmpty = new UnityEngine.UI.Text();

                [UIBindData(nameof(StatsView.Rarity), Map = new object[] { Rarity.Trash, "Trash", Rarity.Common, "Common", Rarity.Rare, "Rare" }, DefaultValue = "Other")]
                public UnityEngine.UI.Text RarityLabel = new UnityEngine.UI.Text();

                [UIBindData(nameof(StatsView.Rarity), Map = new object[] { Rarity.Common, "Common" })]
                public UnityEngine.UI.Text RarityDefaultEmpty = new UnityEngine.UI.Text();

                [UIBindData(nameof(StatsView.Rarity), Map = new object[] { Rarity.Common, 1, Rarity.Rare, 2 }, Format = "T{0}")]
                public UnityEngine.UI.Text RarityFormatted = new UnityEngine.UI.Text();

                [UIBindData(nameof(StatsView.Rarity), Map = new object[] { Rarity.Common, 0.25f, Rarity.Rare, 0.75f })]
                public UnityEngine.UI.Slider RaritySlider = new UnityEngine.UI.Slider();

                [UIBindData(nameof(StatsView.BonusRarity), Map = new object[] { null, "None", Rarity.Epic, "Epic" }, DefaultValue = "Misc")]
                public UnityEngine.UI.Text BonusText = new UnityEngine.UI.Text();

                [UIBindData(nameof(StatsView.Rarity), Target = "color", Converter = nameof(StyleHelpers.RarityColor), ConverterType = typeof(StyleHelpers))]
                public ColorWidget RarityBadge = new ColorWidget();

                [UIBindData(nameof(StatsView.Muted), Invert = true, Mode = UIBindMode.TwoWay)]
                public UnityEngine.UI.Toggle SoundToggle = new UnityEngine.UI.Toggle();

                public static void Run()
                {
                    var window = new StatsWindow();
                    var view = ((IGeneratedViewBinding<StatsView>)window).CreateView(null);
                    ((IGeneratedUIBinding)window).RefreshBindings();

                    static void Expect(bool ok, string message) { if (!ok) throw new Exception(message); }

                    Expect(window.ArrayText.text == "System.String[]", "Format must treat an array as one argument");
                    Expect(window.RarityTag.Tag is byte tag && tag == 7, "Map must preserve the boxed byte type");
                    Expect(window.LevelText.text == "Lv.1", "Format failed");
                    Expect(!window.UnlockedToggle.isOn, "Invert toggle failed");
                    Expect(!window.ActionButton.interactable, "Invert explicit interactable failed");
                    Expect(window.ReadyText.text == "Ready=False", "Invert + Format failed");
                    Expect(window.LockStatus.text == "LOCKED", "BoolMap true failed");
                    Expect(window.WarnOnly.text == "WARN", "Single-branch BoolMap true failed");
                    Expect(window.InvertedBoolMap.text == "[WAIT]", "Invert + BoolMap + Format failed");
                    Expect(window.OnlineText.text == "N/A", "Nullable bool DefaultValue failed");
                    Expect(window.OnlineDefaultEmpty.text == string.Empty, "Nullable bool empty fallback failed");
                    Expect(window.RarityLabel.text == "Common", "EnumMap Common failed");
                    Expect(window.RarityDefaultEmpty.text == "Common", "EnumMap without DefaultValue failed");
                    Expect(window.RarityFormatted.text == "T1", "EnumMap + Format failed");
                    Expect(Math.Abs(window.RaritySlider.value - 0.25f) < 0.0001f, "EnumMap slider failed");
                    Expect(window.BonusText.text == "None", "Nullable enum null arm failed");
                    Expect(window.RarityBadge.color.Equals(new TestColor(200, 200, 200)) && window.RarityBadge.ColorWrites == 1, "Static color converter failed");
                    Expect(window.SoundToggle.isOn, "TwoWay invert initial state failed");

                    // Toggle changes trigger inverse writeback without echoing back into an infinite loop.
                    var notifications = 0;
                    view.Muted.Bind(_ => notifications++);
                    window.SoundToggle.isOn = false;
                    Expect(view.Muted.Value && notifications == 1 && !window.SoundToggle.isOn, "TwoWay invert writeback failed");
                    view.Muted.Value = false;
                    Expect(window.SoundToggle.isOn && notifications == 2, "TwoWay invert view->control failed");

                    view.IsLocked = false;
                    view.Online = false;
                    view.Rarity = Rarity.Unknown;
                    view.BonusRarity = Rarity.Rare;
                    Expect(window.UnlockedToggle.isOn, "Invert toggle update failed");
                    Expect(window.ActionButton.interactable, "Invert interactable update failed");
                    Expect(window.LockStatus.text == "OPEN", "BoolMap false failed");
                    Expect(window.WarnOnly.text == string.Empty, "Single-branch BoolMap omitted FalseValue should default to empty");
                    Expect(window.InvertedBoolMap.text == "[GO]", "Invert + BoolMap + Format update failed");
                    Expect(window.OnlineText.text == "Offline", "Nullable bool false failed");
                    Expect(window.RarityLabel.text == "Other", "EnumMap DefaultValue fallback failed");
                    Expect(window.RarityDefaultEmpty.text == string.Empty, "EnumMap omitted DefaultValue should default to empty");
                    Expect(window.BonusText.text == "Misc", "Nullable enum DefaultValue fallback failed");
                    Expect(window.RarityBadge.ColorWrites == 1, "Unchanged color must skip redundant write");

                    view.Rarity = Rarity.Trash;
                    Expect(window.RarityLabel.text == "Trash", "Negative sbyte enum map failed");
                    view.Rarity = Rarity.Epic;
                    Expect(window.RarityBadge.color.Equals(new TestColor(180, 0, 255)) && window.RarityBadge.ColorWrites == 2, "Epic color write failed");
                }
            }
            """, "StatsWindow");
    }

    [Test]
    public void UnityInstanceAndStaticMethodConvertersAndTwoWayParseErrorPreserveDraft()
    {
        BindingTestHarness.Run("Unity", """
            using System;
            using System.Collections.Generic;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Adapter.Unity.ViewBinding;
            using ObFramework.Plugins.UI;

            public interface ILevelView { }

            public static class LevelConverters
            {
                public static string FormatRatio(float ratio) => $"{(int)Math.Round(ratio * 100f)}%";
                public static float ToPercent(float ratio) => ratio * 100f;
                public static float PercentToRatio(float percent) => percent / 100f;
            }

            public class BaseLevelWindow : UnityEngine.MonoBehaviour
            {
                protected string FormatLevel(int value) => "BASE";
                protected string BasePick(int value) => "base:" + value;
                protected static string BaseStaticPick(int value) => "base-static:" + value;
            }

            public partial class LevelView : AUIView
            {
                [ObservableProperty] private int _level = 5;
                [ObservableProperty] private int _count = 2;
                [ObservableProperty] private float _ratio = 0.4f;
                public BindableProperty<int> Rank { get; } = new BindableProperty<int>(3);
            }

            [BindView(typeof(LevelView), typeof(ILevelView))]
            public partial class LevelWindow : BaseLevelWindow, ILevelView
            {
                [UIBindData(nameof(LevelView.Level), Mode = UIBindMode.TwoWay, Converter = nameof(FormatLevel), ConvertBack = nameof(TryParseLevel))]
                public UnityEngine.UI.InputField LevelInput = new UnityEngine.UI.InputField();

                [UIBindData(nameof(LevelView.Count), Mode = UIBindMode.TwoWay)]
                public UnityEngine.UI.InputField CountInput = new UnityEngine.UI.InputField();

                [UIBindData(nameof(LevelView.Ratio), Converter = nameof(LevelConverters.FormatRatio), ConverterType = typeof(LevelConverters))]
                public UnityEngine.UI.Text RatioText = new UnityEngine.UI.Text();

                [UIBindData(nameof(LevelView.Ratio), Mode = UIBindMode.TwoWay, Converter = nameof(LevelConverters.ToPercent), ConvertBack = nameof(LevelConverters.PercentToRatio), ConverterType = typeof(LevelConverters))]
                public UnityEngine.UI.Slider RatioSlider = new UnityEngine.UI.Slider();

                [UIBindData(nameof(LevelView.Rank), Mode = UIBindMode.TwoWay, Target = "text", Converter = nameof(FormatLevel), ConvertBack = nameof(TryParseLevel))]
                public UnityEngine.UI.InputField RankInput = new UnityEngine.UI.InputField();

                [UIBindData(nameof(LevelView.Level), Converter = nameof(BasePick))]
                public UnityEngine.UI.Text BasePickText = new UnityEngine.UI.Text();

                [UIBindData(nameof(LevelView.Level), Converter = nameof(BaseStaticPick))]
                public UnityEngine.UI.Text BaseStaticPickText = new UnityEngine.UI.Text();

                public readonly List<(string Field, string Prop, object Raw)> ParseErrors = new List<(string, string, object)>();

                // Derived instance method hides BaseLevelWindow.FormatLevel and prefers exact int overload over object.
                private new string FormatLevel(int value) => "Lv." + value;
                private string FormatLevel(object value) => "OBJ:" + value;
                // Deliberate hiding trap: derived methods accept object with incompatible return type int.
                private new int BasePick(object value) => -1;
                private new static int BaseStaticPick(object value) => -1;

                private bool TryParseLevel(string text, out int level)
                {
                    if (text != null && text.StartsWith("Lv.", StringComparison.Ordinal))
                        text = text.Substring(3);
                    return int.TryParse(text, out level) && level >= 1;
                }
                private bool TryParseLevel(string text, out string raw) { raw = text; return false; }

                partial void OnBindingParseError(string fieldName, string propertyName, object rawValue)
                {
                    ParseErrors.Add((fieldName, propertyName, rawValue));
                }

                public static void Run()
                {
                    var window = new LevelWindow();
                    var view = ((IGeneratedViewBinding<LevelView>)window).CreateView(null);
                    ((IGeneratedUIBinding)window).RefreshBindings();

                    static void Expect(bool ok, string message) { if (!ok) throw new Exception(message); }

                    Expect(window.LevelInput.text == "Lv.5", "Derived exact instance converter should win");
                    Expect(window.BasePickText.text == "base:5", "Hidden base instance converter must bind base method");
                    Expect(window.BaseStaticPickText.text == "base-static:5", "Hidden base static converter must bind base static method");
                    Expect(window.CountInput.text == "2", "Built-in int display failed");
                    Expect(window.RatioSlider.value == 40f, "Slider forward converter failed");
                    Expect(window.RatioText.text == "40%", "External static converter failed");
                    Expect(window.RankInput.text == "Lv.3", "Explicit target TwoWay converter failed");

                    var levelWrites = 0;
                    var countWrites = 0;
                    var rankWrites = 0;
                    view.PropertyChanged += prop =>
                    {
                        if (prop == "Level") levelWrites++;
                        if (prop == "Count") countWrites++;
                    };
                    view.Rank.Bind(_ => rankWrites++);

                    // Invalid draft must preserve business value, preserve draft text, and report parse error.
                    window.LevelInput.text = "Lv.bad";
                    Expect(view.Level == 5, "Invalid ConvertBack changed Level");
                    Expect(window.LevelInput.text == "Lv.bad", "Invalid draft was overwritten");
                    Expect(levelWrites == 0, "Invalid ConvertBack notified Level");
                    Expect(window.ParseErrors.Count == 1 && window.ParseErrors[0].Field == "LevelInput" &&
                           window.ParseErrors[0].Prop == "Level" && (string)window.ParseErrors[0].Raw == "Lv.bad",
                        "Parse error callback payload mismatch");

                    // Built-in TryParse failure also reports feedback and preserves draft.
                    window.CountInput.text = "not-a-number";
                    Expect(view.Count == 2 && window.CountInput.text == "not-a-number" && countWrites == 0,
                        "Built-in TryParse failure must preserve value and draft");
                    Expect(window.ParseErrors.Count == 2 && window.ParseErrors[1].Prop == "Count", "Count parse error missing");

                    // Valid follow-up input commits cleanly without a writeback loop (including shorthand "12" -> "Lv.12").
                    window.LevelInput.text = "12";
                    Expect(view.Level == 12 && window.LevelInput.text == "Lv.12" && levelWrites == 1,
                        "Valid shorthand follow-up failed");

                    window.CountInput.text = "9";
                    Expect(view.Count == 9 && window.CountInput.text == "9" && countWrites == 1,
                        "Valid built-in follow-up failed");

                    // Explicit Target = "text" TwoWay bindable property invalid then valid input.
                    window.RankInput.text = "0";
                    Expect(view.Rank.Value == 3 && window.RankInput.text == "0" && rankWrites == 0,
                        "Bindable ConvertBack failure must preserve value and draft");
                    window.RankInput.text = "Lv.8";
                    Expect(view.Rank.Value == 8 && window.RankInput.text == "Lv.8" && rankWrites == 1,
                        "Bindable ConvertBack valid follow-up failed");

                    // Direct total ConvertBack on Slider works without loops.
                    window.RatioSlider.value = 75f;
                    Expect(Math.Abs(view.Ratio - 0.75f) < 0.0001f, "Slider total ConvertBack failed");
                }
            }
            """, "LevelWindow");
    }

    [Test]
    public void NullableContextCompilesOnBindingParseErrorHook()
    {
        var result = UnityBindingTestHarness.Generate("""
            using ObFramework.Core.ViewBinding;
            using ObFramework.Adapter.Unity.ViewBinding;
            using ObFramework.Plugins.UI;

            public interface INullableContract { }
            public partial class NullableView : AUIView
            {
                [ObservableProperty] private int _age = 10;
            }

            [BindView(typeof(NullableView), typeof(INullableContract))]
            public partial class NullableWindow : UnityEngine.MonoBehaviour, INullableContract
            {
                [UIBindData(nameof(NullableView.Age), Mode = UIBindMode.TwoWay)]
                public UnityEngine.UI.InputField AgeInput = new UnityEngine.UI.InputField();

                public string? LastError;
                partial void OnBindingParseError(string fieldName, string propertyName, object? rawValue)
                {
                    LastError = $"{fieldName}:{propertyName}={rawValue}";
                }
            }
            """, emit: true, nullable: true);

        Assert.That(result.GeneratorDiagnostics, Is.Empty, UnityBindingTestHarness.FormatDiagnostics(result.GeneratorDiagnostics));
        Assert.That(result.EmitResult!.Success, Is.True, UnityBindingTestHarness.FormatDiagnostics(result.EmitResult.Diagnostics));
    }

    [TestCase("""
        [UIBindData(nameof(DiagView.Level), Converter = nameof(AsSpan), Format = "{0}")]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU104", "Span<int>")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Level), Converter = "MissingMethod")]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU108", "was not found")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Level), Converter = nameof(ExternalHelper.InstanceOnly), ConverterType = typeof(ExternalHelper))]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU108", "static")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Level), Converter = nameof(ConflictMember))]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU108", "non-method")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Level), Converter = nameof(Ambiguous))]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU108", "ambiguous")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Level), Converter = nameof(VoidMethod))]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU104", "void")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Level), Converter = nameof(ReturnsInt))]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU104", "incompatible")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Level), Mode = UIBindMode.TwoWay, Converter = nameof(FormatInt))]
        public UnityEngine.UI.InputField Field = new UnityEngine.UI.InputField();
        """, "OBFU103", "ConvertBack")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Level), Mode = UIBindMode.TwoWay, Converter = nameof(FormatInt), ConvertBack = nameof(AmbiguousBack))]
        public UnityEngine.UI.InputField Field = new UnityEngine.UI.InputField();
        """, "OBFU108", "ambiguous")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Level), ConvertBack = nameof(TryParseInt))]
        public UnityEngine.UI.InputField Field = new UnityEngine.UI.InputField();
        """, "OBFU107", "TwoWay")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Flag), TrueValue = "Y", FalseValue = "N", Mode = UIBindMode.TwoWay)]
        public UnityEngine.UI.InputField Field = new UnityEngine.UI.InputField();
        """, "OBFU103", "ConvertBack")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Rarity), Map = new object[] { DiagRarity.A }, DefaultValue = "?")]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU107", "even")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Rarity), Map = new object[] { DiagRarity.A, "A", DiagRarity.A, "B" })]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU107", "duplicate")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Rarity), Map = new object[] { OtherRarity.X, "X" })]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU104", "expected")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Rarity), Map = new object[] { null, "Null" })]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU107", "non-nullable")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Level), Invert = true)]
        public UnityEngine.UI.Toggle Field = new UnityEngine.UI.Toggle();
        """, "OBFU104", "bool")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Flag), Converter = nameof(FormatBool), Invert = true)]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU107", "cannot combine")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Level), DefaultValue = "x")]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU107", "DefaultValue")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Flag), TrueValue = new int[] { 1 }, Format = "{0}")]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU107", "array")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Flag), FalseValue = new string[] { "a" }, Format = "{0}")]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU107", "array")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Rarity), Map = new object[] { DiagRarity.A, new int[] { 1 } }, Format = "{0}")]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU107", "array")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Rarity), Map = new object[] { DiagRarity.A, "ok" }, DefaultValue = new int[] { 1 }, Format = "{0}")]
        public UnityEngine.UI.Text Field = new UnityEngine.UI.Text();
        """, "OBFU107", "array")]
    [TestCase("""
        [UIBindData(nameof(DiagView.Flag), Format = "{0}")]
        public UnityEngine.UI.Toggle Field = new UnityEngine.UI.Toggle();
        """, "OBFU104", "formatted string")]
    public void InvalidTransformsReportLocatedDiagnostics(string fieldSnippet, string expectedId, string expectedText)
    {
        var source = $$"""
            using ObFramework.Core.ViewBinding;
            using ObFramework.Adapter.Unity.ViewBinding;
            using ObFramework.Plugins.UI;

            public enum DiagRarity { A, B }
            public enum OtherRarity { X }
            public interface IDiagContract { }
            public class ExternalHelper { public string InstanceOnly(int x) => x.ToString(); }

            public partial class DiagView : AUIView
            {
                [ObservableProperty] private int _level;
                [ObservableProperty] private bool _flag;
                [ObservableProperty] private DiagRarity _rarity;
            }

            [BindView(typeof(DiagView), typeof(IDiagContract))]
            public partial class DiagWindow : UnityEngine.MonoBehaviour, IDiagContract
            {
                public int ConflictMember;
                private static System.Span<int> AsSpan(int x) => default;
                private void VoidMethod(int x) { }
                private int ReturnsInt(int x) => x;
                private string FormatInt(int x) => x.ToString();
                private string FormatBool(bool b) => b.ToString();
                private string Ambiguous(long x) => x.ToString();
                private string Ambiguous(double x) => x.ToString();
                private bool TryParseInt(string s, out int x) => int.TryParse(s, out x);
                private bool AmbiguousBack(string s, out int x) => int.TryParse(s, out x);
                private int AmbiguousBack(string s) => int.Parse(s);
                {{fieldSnippet}}
            }
            """;

        var error = BindingTestHarness.AssertError("Unity", source, expectedId, "UIBindData(");
        Assert.That(error.GetMessage(), Does.Contain(expectedText).IgnoreCase);
    }

    [TestCase("Godot")]
    [TestCase("UnrealSharp")]
    public void PortableGeneratorsExecuteTransformsAndPreserveDraft(string engine)
    {
        var controls = new PortableControls(engine);
        var source = $$"""
            using System;
            using ObFramework.Core;
            using ObFramework.Core.ViewBinding;
            using ObFramework.Plugins.UI;
            using ObFramework.Plugins.UI.Controls;
            using {{controls.Native}};

            public enum Tier { Normal, Gold }
            public interface IPortablePanel { }
            public partial class PortablePanelView : AUIView, IController
            {
                [ObservableProperty] private int _level = 4;
                [ObservableProperty] private bool _disabled = false;
                [ObservableProperty] private Tier _tier = Tier.Gold;
            }

            [BindView(typeof(PortablePanelView), typeof(IPortablePanel))]
            public partial class PortablePanel : {{controls.Node}}, IPortablePanel
            {
                [UIBindData(nameof(PortablePanelView.Tier), Map = new object[] { Tier.Normal, "N", Tier.Gold, "G" }, Format = "[{0}]")]
                public {{controls.Label}} TierLabel = new {{controls.Label}}();

                [UIBindData(nameof(PortablePanelView.Disabled), Invert = true, Mode = UIBindMode.TwoWay)]
                public {{controls.Toggle}} EnabledToggle = new {{controls.Toggle}}();

                [UIBindData(nameof(PortablePanelView.Level), Mode = UIBindMode.TwoWay, Converter = nameof(FormatLevel), ConvertBack = nameof(ParseLevel))]
                public {{controls.Input}} LevelInput = new {{controls.Input}}();

                [UIBindData(nameof(PortablePanelView.Level), Converter = nameof(Pick))]
                public {{controls.Label}} ForwardOverloadLabel = new {{controls.Label}}();

                [UIBindData(nameof(PortablePanelView.Level), Converter = nameof(Pick), Format = "[{0}]")]
                public {{controls.Label}} ForwardFormattedOverloadLabel = new {{controls.Label}}();

                public string LastError;
                private static string FormatLevel(int v) => "Lv." + v;
                // Deliberate CS0121 trap if generated code emits `out var __converted`.
                private static bool ParseLevel(string text, out int v)
                {
                    if (text != null && text.StartsWith("Lv.", StringComparison.Ordinal)) text = text.Substring(3);
                    return int.TryParse(text, out v) && v > 0;
                }
                private static bool ParseLevel(string text, out string v) { v = text; return false; }
                private static bool ParseLevel(object text, out int v) { v = -1; return false; }
                // Deliberate wrong-overload trap: int source + string target must call string Pick(object), while Format prefers exact int Pick(int).
                private static int Pick(int v) => v * 10;
                private static string Pick(object v) => "obj:" + v;
                partial void OnBindingParseError(string fieldName, string propertyName, object rawValue) => LastError = propertyName + "=" + rawValue;

                public static void Run()
                {
                    var panel = new PortablePanel();
                    var view = ((IGeneratedViewBinding<PortablePanelView>)panel).CreateView(null);
                    var binding = (IGeneratedUIBinding)panel;
                    binding.Attach(view);
                    binding.RefreshBindings();

                    static void Expect(bool ok, string msg) { if (!ok) throw new Exception(msg); }
                    Expect(panel.TierLabel.Text == "[G]", "Map + Format failed");
                    Expect(panel.EnabledToggle.Value, "Invert toggle initial failed");
                    Expect(panel.LevelInput.Text == "Lv.4", "Static Converter failed");
                    Expect(panel.ForwardOverloadLabel.Text == "obj:4", "Forward overload must bind selected string Pick(object)");
                    Expect(panel.ForwardFormattedOverloadLabel.Text == "[40]", "Formatted forward overload must bind exact int Pick(int)");

                    panel.EnabledToggle.SimulateToggle(false);
                    Expect(view.Disabled, "TwoWay invert writeback failed");

                    panel.LevelInput.SimulateInput("oops");
                    Expect(view.Level == 4 && panel.LevelInput.Text == "oops" && panel.LastError == "Level=oops", "Draft/error failed");
                    panel.LevelInput.SimulateInput("9");
                    Expect(view.Level == 9 && panel.LevelInput.Text == "Lv.9", "Follow-up commit failed");
                    Expect(panel.ForwardOverloadLabel.Text == "obj:9" && panel.ForwardFormattedOverloadLabel.Text == "[90]", "Overload refresh failed");
                }
            }
            """;

        BindingTestHarness.Run(engine, source, "PortablePanel", controls.Source);
    }
}
