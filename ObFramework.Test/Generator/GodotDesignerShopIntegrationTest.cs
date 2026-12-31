using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ObFramework.Core;
using ObFramework.Plugins.UI;

namespace ObFramework.Test.Generator;

/// <summary>
/// Compiles the real Godot UI Designer output for the #18 shop scenario in C# 9 together with
/// CdeGenerator and ObFramework.Generator.Godot.ViewBindingGenerator, exercising BindableProperty,
/// multi-target bindings, format, invert, bool/enum maps, local and static converters, ConvertBack
/// draft preservation, CanExecute + dependencies, unobservable refresh warnings, and manual preservation.
/// </summary>
[TestFixture]
public sealed class GodotDesignerShopIntegrationTest
{
    private static string? FindPackagesRoot()
    {
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "Packages", "Godot", "obframework-editor", "addons", "obf", "Designer");
            if (Directory.Exists(candidate))
                return Path.Combine(dir.FullName, "Packages");
        }
        return null;
    }

    private static readonly Lazy<Assembly> Designer = new(CompileDesignerAssembly);

    private static Assembly CompileDesignerAssembly()
    {
        var packagesRoot = FindPackagesRoot();
        if (packagesRoot == null)
            Assert.Ignore("Packages submodule is not present.");

        var designerDir = Path.Combine(packagesRoot!, "Godot", "obframework-editor", "addons", "obf", "Designer");
        var editorCoreDir = Path.Combine(packagesRoot!, "Core", "ObFramework.Editor.Core");
        var designerSources = Directory.EnumerateFiles(designerDir, "GodotDesigner*.cs")
            .Concat(Directory.EnumerateFiles(editorCoreDir, "*.cs"))
            .Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path),
                new CSharpParseOptions(LanguageVersion.CSharp9, preprocessorSymbols: new[] { "TOOLS" }), path))
            .ToArray();

        var platformRefs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Distinct()
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList();

        var designerCompilation = CSharpCompilation.Create(
            $"DesignerShop_{Guid.NewGuid():N}",
            designerSources,
            platformRefs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var designerStream = new MemoryStream();
        var designerEmit = designerCompilation.Emit(designerStream);
        Assert.That(designerEmit.Success, Is.True, string.Join(Environment.NewLine, designerEmit.Diagnostics));
        return Assembly.Load(designerStream.ToArray());
    }

    [Test]
    public void ShopWindowGeneratedInCSharp9RunsConversionsDraftPreservationAndSingleSubmit()
    {
        var designerAsm = Designer.Value;
        var configType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerConfig")!;
        var entryType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerBindingEntry")!;
        var constType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerConstant")!;
        var constKindType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerConstantKind")!;
        var mapEntryType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerMapEntry")!;
        var kindType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerBindingKind")!;
        var modeType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerBindMode")!;
        var workspaceType = designerAsm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerWorkspace")!;

        object Const(string kind, string value, string? enumType = null)
        {
            var c = Activator.CreateInstance(constType)!;
            constType.GetProperty("Kind")!.SetValue(c, Enum.Parse(constKindType, kind));
            constType.GetProperty("Value")!.SetValue(c, value);
            if (enumType != null) constType.GetProperty("EnumType")!.SetValue(c, enumType);
            return c;
        }

        object MapPair(object key, object value)
        {
            var p = Activator.CreateInstance(mapEntryType)!;
            mapEntryType.GetProperty("Key")!.SetValue(p, key);
            mapEntryType.GetProperty("Value")!.SetValue(p, value);
            return p;
        }

        var config = Activator.CreateInstance(configType)!;
        configType.GetProperty("Namespace")!.SetValue(config, "Game.UI");
        configType.GetProperty("ViewName")!.SetValue(config, "ShopView");
        configType.GetProperty("WindowName")!.SetValue(config, "ShopWindow");
        configType.GetProperty("ContractName")!.SetValue(config, "IShopContract");
        configType.GetProperty("ArchitectureType")!.SetValue(config, "Game.ShopArchitecture");
        configType.GetProperty("Level")!.SetValue(config, "Common");
        configType.GetProperty("ScriptDirectory")!.SetValue(config, "UI/Shop");

        var list = (System.Collections.IList)configType.GetProperty("Bindings")!.GetValue(config)!;
        object Entry(string nodePath, string controlType, string field, string kind, string member, string dataType = "string", string mode = "OneWay", string? target = null)
        {
            var e = Activator.CreateInstance(entryType)!;
            entryType.GetProperty("NodePath")!.SetValue(e, nodePath);
            entryType.GetProperty("ControlType")!.SetValue(e, controlType);
            entryType.GetProperty("FieldName")!.SetValue(e, field);
            entryType.GetProperty("Kind")!.SetValue(e, Enum.Parse(kindType, kind));
            entryType.GetProperty("MemberName")!.SetValue(e, member);
            entryType.GetProperty("DataType")!.SetValue(e, dataType);
            entryType.GetProperty("Mode")!.SetValue(e, Enum.Parse(modeType, mode));
            if (target != null) entryType.GetProperty("Target")!.SetValue(e, target);
            return e;
        }

        var gold = Entry("GoldLabel", "Label", "_goldLabel", "Data", "Gold", "int");
        entryType.GetProperty("Format")!.SetValue(gold, "Gold: {0}");
        list.Add(gold);

        list.Add(Entry("NameLabel", "Label", "_nameLabel", "Data", "ItemName", "string"));
        list.Add(Entry("NameLabel", "Label", "_nameLabel", "Data", "HasSelection", "bool", target: "Visible"));
        var nameColor = Entry("NameLabel", "Label", "_nameLabel", "Data", "Rarity", "Game.UI.ItemRarity", target: "Modulate");
        entryType.GetProperty("Converter")!.SetValue(nameColor, "RarityColor");
        list.Add(nameColor);

        var rarity = Entry("RarityLabel", "Label", "_rarityLabel", "Data", "Rarity", "Game.UI.ItemRarity");
        var mapListType = typeof(List<>).MakeGenericType(mapEntryType);
        var mapList = (System.Collections.IList)Activator.CreateInstance(mapListType)!;
        mapList.Add(MapPair(Const("Enum", "Common", "Game.UI.ItemRarity"), Const("String", "CommonItem")));
        mapList.Add(MapPair(Const("Enum", "Rare", "Game.UI.ItemRarity"), Const("String", "RareItem")));
        entryType.GetProperty("Map")!.SetValue(rarity, mapList);
        entryType.GetProperty("DefaultValue")!.SetValue(rarity, Const("String", "Unknown"));
        list.Add(rarity);

        var rarityTip = Entry("RarityLabel", "Label", "_rarityLabel", "Data", "Price", "int", target: "TooltipText");
        entryType.GetProperty("Converter")!.SetValue(rarityTip, "FormatTooltip");
        entryType.GetProperty("ConverterType")!.SetValue(rarityTip, "Game.UI.ShopConverters");
        list.Add(rarityTip);

        var price = Entry("PriceInput", "LineEdit", "_priceInput", "Data", "Price", "int", "TwoWay");
        entryType.GetProperty("Converter")!.SetValue(price, "FormatPrice");
        entryType.GetProperty("ConvertBack")!.SetValue(price, "TryParsePrice");
        list.Add(price);

        var stock = Entry("StockLabel", "Label", "_stockLabel", "Data", "PlainStock", "int");
        entryType.GetProperty("Format")!.SetValue(stock, "Stock: {0}");
        list.Add(stock);

        var buy = Entry("BuyButton", "Button", "_buyButton", "Command", "BuyCommand");
        entryType.GetProperty("CanExecute")!.SetValue(buy, "CanBuy");
        entryType.GetProperty("CanExecuteDependsOn")!.SetValue(buy, new List<string> { "Price", "Gold" });
        list.Add(buy);

        var buyText = Entry("BuyButton", "Button", "_buyButton", "Data", "CanAfford", "bool", target: "Text");
        entryType.GetProperty("TrueValue")!.SetValue(buyText, Const("String", "Buy"));
        entryType.GetProperty("FalseValue")!.SetValue(buyText, Const("String", "NoGold"));
        list.Add(buyText);

        var detailDesc = Entry("DetailLabel", "Label", "_detailLabel", "Data", "SelectedItem.Stats.Description", "string");
        entryType.GetProperty("Format")!.SetValue(detailDesc, "Desc: {0}");
        list.Add(detailDesc);

        var invertCheck = Entry("DiscountCheck", "CheckBox", "_discountCheck", "Data", "IsSoldOut", "bool", "TwoWay");
        entryType.GetProperty("Invert")!.SetValue(invertCheck, true);
        list.Add(invertCheck);

        entryType.GetProperty("Target")!.SetValue(price, "Text");
        var confirm = Entry("PriceInput", "LineEdit", "_priceInput", "Command", "ConfirmPriceCommand");
        entryType.GetProperty("CommandParameterType")!.SetValue(confirm, "string");
        list.Add(confirm);

        var tempRoot = Directory.CreateDirectory(Path.Combine(TestContext.CurrentContext.TestDirectory, "ob5-c-roslyn-" + Guid.NewGuid().ToString("N")));
        try
        {
            const string extras = """
                #nullable enable
                using ObFramework.Core;
                using ObFramework.Plugins.UI;
                namespace Game.UI
                {
                    public enum ItemRarity { Common, Rare }
                    public sealed class ShopItemStats
                    {
                        public BindableProperty<string> Description { get; } = new BindableProperty<string>("");
                    }
                    public sealed class ShopItem
                    {
                        public string Name = "";
                        public int Price;
                        public ItemRarity Rarity;
                        public int Stock;
                        public ShopItemStats Stats { get; set; } = new ShopItemStats();
                    }
                    public partial class ShopView : AUIView
                    {
                        public BindableProperty<int> Gold { get; } = new BindableProperty<int>(100);
                        public BindableProperty<ShopItem?> SelectedItem { get; } = new BindableProperty<ShopItem?>(null);
                        public int PlainStock { get; set; }
                        public int BuyCount;
                        public int ConfirmCount;
                        public string Confirmed;
                        [ObservableProperty]
                        public bool CanAfford => HasSelection && !IsSoldOut && Gold.Value >= Price && Price > 0;
                        public ShopView()
                        {
                            Gold.Bind(_ => { NotifyPropertyChanged(nameof(CanAfford)); NotifyCommandStateChanged(nameof(BuyCommand)); });
                        }
                        public void Select(ShopItem? item)
                        {
                            SelectedItem.Value = item;
                            if (item == null) { HasSelection = false; ItemName = ""; Price = 0; PlainStock = 0; IsSoldOut = false; NotifyPropertyChanged(nameof(PlainStock)); return; }
                            HasSelection = true;
                            ItemName = item.Name;
                            Rarity = item.Rarity;
                            Price = item.Price;
                            PlainStock = item.Stock;
                            IsSoldOut = item.Stock <= 0;
                            NotifyPropertyChanged(nameof(PlainStock));
                        }
                        partial void OnBuy() { BuyCount++; Gold.Value -= Price; }
                        partial void OnConfirmPrice(string value) { ConfirmCount++; Confirmed = value; }
                        private bool CanBuy() => CanAfford;
                    }
                    public static class ShopConverters
                    {
                        public static string FormatTooltip(int price) => "Unit " + price;
                    }
                }
                """;
            File.WriteAllText(Path.Combine(tempRoot.FullName, "ShopExtras.cs"), extras);
            var shopDir = Directory.CreateDirectory(Path.Combine(tempRoot.FullName, "UI", "Shop"));
            const string shopWindowManual = """
                #nullable enable
                using Godot;
                using ObFramework.Plugins.Godot.UI;
                namespace Game.UI
                {
                    public partial class ShopWindow : AUIWindow
                    {
                        public int ParseErrorCount;
                        private Color RarityColor(ItemRarity r) => r == ItemRarity.Rare ? new Color(1f, 0.8f, 0.2f) : new Color(1f, 1f, 1f);
                        private string FormatPrice(int value) => value.ToString();
                        private bool TryParsePrice(string raw, out int value)
                        {
                            if (int.TryParse(raw, out value) && value > 0) return true;
                            value = 0;
                            return false;
                        }
                        partial void OnBindingParseError(string fieldName, string propertyName, object rawValue) => ParseErrorCount++;
                    }
                }
                """;
            File.WriteAllText(Path.Combine(shopDir.FullName, "ShopWindow.cs"), shopWindowManual);

            var run = workspaceType.GetMethod("Run")!.Invoke(null, new object?[] { tempRoot.FullName, config, "res://UI/Shop/ShopWindow.tscn", null, true })!;
            var diags = ((System.Collections.IEnumerable)run.GetType().GetProperty("Diagnostics")!.GetValue(run)!).Cast<object>().ToList();
            Assert.That(run.GetType().GetProperty("Success")!.GetValue(run), Is.EqualTo(true), string.Join(Environment.NewLine, diags));
            Assert.That(diags.Count(d => d.ToString()!.Contains("OBFD213") && d.ToString()!.Contains("StockLabel")), Is.EqualTo(1));
            Assert.That(diags.Count(d => d.ToString()!.Contains("OBFD213") && d.ToString()!.Contains("DetailLabel")), Is.EqualTo(1));
            Assert.That(File.ReadAllText(Path.Combine(shopDir.FullName, "ShopWindow.cs")), Is.EqualTo(shopWindowManual));

            // Regenerate after changing CanExecute dependencies
            // without touching hand-written OnBuy.
            var viewManualPath = Path.Combine(shopDir.FullName, "ShopView.cs");
            var viewManualBefore = File.ReadAllText(viewManualPath);
            entryType.GetProperty("CanExecuteDependsOn")!.SetValue(buy, new List<string> { "Price", "Gold", "IsSoldOut", "HasSelection" });
            var run2 = workspaceType.GetMethod("Run")!.Invoke(null, new object?[] { tempRoot.FullName, config, "res://UI/Shop/ShopWindow.tscn", null, true })!;
            var diags2 = ((System.Collections.IEnumerable)run2.GetType().GetProperty("Diagnostics")!.GetValue(run2)!).Cast<object>().ToList();
            Assert.That(run2.GetType().GetProperty("Success")!.GetValue(run2), Is.EqualTo(true), string.Join(Environment.NewLine, diags2));
            Assert.That(File.ReadAllText(viewManualPath), Is.EqualTo(viewManualBefore));

            var generatedSources = Directory.EnumerateFiles(tempRoot.FullName, "*.cs", SearchOption.AllDirectories)
                .Select(File.ReadAllText)
                .ToList();

            const string stub = """
                using System;
                using System.Collections.Generic;
                using ObFramework.Core;
                using ObFramework.Plugins.UI;
                namespace Godot
                {
                    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
                    public sealed class ExportAttribute : Attribute { }
                    public struct Color { public float R, G, B; public Color(float r, float g, float b) { R = r; G = g; B = b; } }
                    public class GodotObject { }
                    public class Node : GodotObject
                    {
                        public readonly Dictionary<string, Node> Children = new();
                        public T GetNodeOrNull<T>(string path) where T : Node => Children.TryGetValue(path, out var node) ? node as T : null;
                        public virtual void _Ready() { }
                    }
                    public class Control : Node { public bool Visible = true; public Color Modulate = new Color(1, 1, 1); public string TooltipText = ""; }
                    public class Label : Control { public string Text = ""; }
                    public class LineEdit : Control
                    {
                        private string _text = "";
                        public bool Editable = true;
                        public event Action<string> TextChanged;
                        public event Action<string> TextSubmitted;
                        public string Text { get => _text; set { _text = value; } }
                        public void Type(string raw) { _text = raw; TextChanged?.Invoke(raw); }
                        public void Submit() => TextSubmitted?.Invoke(_text);
                    }
                    public class BaseButton : Control { public bool Disabled; public string Text = ""; }
                    public class CheckBox : BaseButton
                    {
                        private bool _pressed;
                        public event Action<bool> Toggled;
                        public bool ButtonPressed { get => _pressed; set => _pressed = value; }
                        public void SetPressedNoSignal(bool v) => _pressed = v;
                        public void ToggleUser(bool v) { _pressed = v; Toggled?.Invoke(v); }
                    }
                    public class Button : BaseButton
                    {
                        public event Action Pressed;
                        public void Press() { if (!Disabled) Pressed?.Invoke(); }
                    }
                }
                namespace ObFramework.Plugins.Godot.UI
                {
                    public abstract partial class AUIWindow : global::Godot.Control, IUIWindow
                    {
                        public abstract IArchitecture GetArchitecture();
                        public abstract EUILevel Level { get; }
                    }
                    public static class GeneratedUIBindingRuntime
                    {
                        public static bool IsValid(global::Godot.GodotObject control) => control != null;
                        public static Action BindChange(global::Godot.LineEdit control, Action<string> callback)
                        {
                            control.TextChanged += callback;
                            return () => control.TextChanged -= callback;
                        }
                        public static Action BindChange(global::Godot.CheckBox control, Action<bool> callback)
                        {
                            control.Toggled += callback;
                            return () => control.Toggled -= callback;
                        }
                        public static Action BindCommand(global::Godot.Button control, Action callback)
                        {
                            control.Pressed += callback;
                            return () => control.Pressed -= callback;
                        }
                        public static Action BindCommand(global::Godot.LineEdit control, Action<string> callback)
                        {
                            control.TextSubmitted += callback;
                            return () => control.TextSubmitted -= callback;
                        }
                        public static void SetValue(global::Godot.Label control, string value) { if (control.Text != value) control.Text = value; }
                        public static void SetValue(global::Godot.LineEdit control, string value) { if (control.Text != value) control.Text = value; }
                        public static void SetValue(global::Godot.CheckBox control, bool value) => control.SetPressedNoSignal(value);
                        public static void SetInteractable(global::Godot.BaseButton control, bool value) => control.Disabled = !value;
                        public static void SetInteractable(global::Godot.LineEdit control, bool value) => control.Editable = value;
                        public static void Send(global::Godot.Node context, AUIView view, ACommand command) =>
                            UIBindingDispatch.Send(view, command, Report);
                        public static void Report(Exception error) => throw error;
                    }
                }
                namespace Game
                {
                    public sealed class ShopArchitecture : AArchitecture<ShopArchitecture> { protected override void Init() { } }
                }
                public static class Harness
                {
                    public static void Run()
                    {
                        var window = new Game.UI.ShopWindow();
                        var gold = new Godot.Label();
                        var name = new Godot.Label();
                        var rarity = new Godot.Label();
                        var price = new Godot.LineEdit();
                        var stock = new Godot.Label();
                        var buy = new Godot.Button();
                        var detail = new Godot.Label();
                        var discount = new Godot.CheckBox();
                        window.Children["GoldLabel"] = gold;
                        window.Children["NameLabel"] = name;
                        window.Children["RarityLabel"] = rarity;
                        window.Children["PriceInput"] = price;
                        window.Children["StockLabel"] = stock;
                        window.Children["BuyButton"] = buy;
                        window.Children["DetailLabel"] = detail;
                        window.Children["DiscountCheck"] = discount;
                        window._Ready();

                        var view = ((ObFramework.Core.ViewBinding.IGeneratedViewBinding<Game.UI.ShopView>)window).CreateView(Game.ShopArchitecture.Interface);
                        ((ObFramework.Core.ICanSetArchitecture)view).SetArchitecture(Game.ShopArchitecture.Interface);
                        var bindings = (ObFramework.Plugins.UI.Controls.IGeneratedUIBinding)window;
                        bindings.Attach(view);
                        bindings.RefreshBindings();

                        if (gold.Text != "Gold: 100" || name.Visible || detail.Text != "" || !buy.Disabled || buy.Text != "NoGold")
                            throw new Exception($"Initial state mismatch: gold={gold.Text}, vis={name.Visible}, detail={detail.Text}, dis={buy.Disabled}, buy={buy.Text}");

                        var sword = new Game.UI.ShopItem { Name = "Sword", Price = 40, Rarity = Game.UI.ItemRarity.Rare, Stock = 5 };
                        sword.Stats.Description.Value = "Sharp blade";
                        view.Select(sword);
                        if (name.Text != "Sword" || !name.Visible || Math.Abs(name.Modulate.G - 0.8f) > 0.01f ||
                            rarity.Text != "RareItem" || rarity.TooltipText != "Unit 40" || detail.Text != "Desc: Sharp blade" || stock.Text != "Stock: 5" ||
                            buy.Disabled || buy.Text != "Buy" || !discount.ButtonPressed)
                            throw new Exception($"Select failed: name={name.Text}, rarity={rarity.Text}, tip={rarity.TooltipText}, detail={detail.Text}, stock={stock.Text}, buy={buy.Text}/{buy.Disabled}");

                        // Updating leaf BindableProperty updates nested path; null intermediate skips Format and clears.
                        sword.Stats.Description.Value = "Upgraded blade";
                        if (detail.Text != "Desc: Upgraded blade") throw new Exception($"Nested leaf update failed: {detail.Text}");
                        var shield = new Game.UI.ShopItem { Name = "Shield", Price = 20 };
                        shield.Stats.Description.Value = "Guard";
                        view.Select(shield);
                        sword.Stats.Description.Value = "Stale";
                        if (detail.Text != "Desc: Guard") throw new Exception("Previous item still drives details");
                        view.Select(sword);
                        if (detail.Text != "Desc: Stale") throw new Exception("Returning item did not refresh");
                        var savedStats = sword.Stats;
                        sword.Stats = null;
                        bindings.RefreshBindings();
                        if (detail.Text != "") throw new Exception($"Broken intermediate must skip Format and clear: '{detail.Text}'");
                        sword.Stats = savedStats;
                        view.Select(null);
                        if (detail.Text != "") throw new Exception($"Nested null clear failed: {detail.Text}");
                        view.Select(sword);

                        // Invalid price preserves draft and leaves View.Price unchanged.
                        price.Type("-10");
                        if (view.Price != 40 || price.Text != "-10" || window.ParseErrorCount != 1)
                            throw new Exception($"Invalid price failed: price={view.Price}, draft={price.Text}, errs={window.ParseErrorCount}");

                        // Valid price writes back and updates Buy button CanExecute via NotifyCanExecuteChangedFor.
                        price.Type("150");
                        if (view.Price != 150 || !buy.Disabled || buy.Text != "NoGold" || rarity.TooltipText != "Unit 150")
                            throw new Exception($"Over-budget price failed: price={view.Price}, dis={buy.Disabled}, tip={rarity.TooltipText}");
                        price.Type("60");
                        if (view.Price != 60 || buy.Disabled || buy.Text != "Buy")
                            throw new Exception($"Affordable price failed: price={view.Price}, dis={buy.Disabled}");

                        // ConfirmPriceCommand executes on Enter/Submit.
                        price.Submit();
                        if (view.ConfirmCount != 1 || view.Confirmed != "60")
                            throw new Exception($"ConfirmPriceCommand failed: {view.ConfirmCount}");

                        // Invert TwoWay CheckBox toggles IsSoldOut and disables Buy.
                        discount.ToggleUser(false);
                        if (!view.IsSoldOut || !buy.Disabled)
                            throw new Exception($"Invert TwoWay toggle failed: soldOut={view.IsSoldOut}, dis={buy.Disabled}");
                        discount.ToggleUser(true);
                        if (view.IsSoldOut || buy.Disabled)
                            throw new Exception($"Invert TwoWay restore failed: soldOut={view.IsSoldOut}, dis={buy.Disabled}");

                        // Suspended click ignored; repeated RefreshBindings does not duplicate Buy subscriptions;
                        // second click after CanAfford becomes false is blocked.
                        bindings.SuspendBindings();
                        buy.Press();
                        if (view.BuyCount != 0) throw new Exception("Suspended Buy must be ignored.");
                        bindings.RefreshBindings();
                        bindings.RefreshBindings();
                        buy.Press();
                        buy.Press();
                        if (view.BuyCount != 1 || view.Gold.Value != 40 || gold.Text != "Gold: 40" || !buy.Disabled)
                            throw new Exception($"Buy failed: count={view.BuyCount}, gold={view.Gold.Value}, label={gold.Text}, dis={buy.Disabled}");
                    }
                }
                """;

            var shop = BindingTestHarness.Generate("Godot", stub, additionalSources: generatedSources.ToArray());
            Assert.That(shop.GeneratorDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
            Assert.That(shop.EmitResult!.Success, Is.True, BindingTestHarness.FormatDiagnostics(shop.EmitResult.Diagnostics));
            BindingTestHarness.RunExercise(shop, "Harness");
        }
        finally
        {
            tempRoot.Delete(recursive: true);
        }
    }

    [Test]
    public void FirstTimeWindowTemplateAndSingleParamConvertBackCompileCleanlyInCSharp9()
    {
        var asm = Designer.Value;
        var cfgType = asm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerConfig")!;
        var entryType = asm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerBindingEntry")!;
        var modeType = asm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerBindMode")!;
        var workspaceType = asm.GetType("ObFramework.GodotEditor.Designer.GodotDesignerWorkspace")!;

        var cfg = Activator.CreateInstance(cfgType)!;
        cfgType.GetProperty("Namespace")!.SetValue(cfg, "Game.UI");
        cfgType.GetProperty("ViewName")!.SetValue(cfg, "StubView");
        cfgType.GetProperty("WindowName")!.SetValue(cfg, "StubWindow");
        cfgType.GetProperty("ContractName")!.SetValue(cfg, "IStubContract");
        cfgType.GetProperty("ArchitectureType")!.SetValue(cfg, "Game.StubArch");
        cfgType.GetProperty("ScriptDirectory")!.SetValue(cfg, "UI/Stub");
        var bindings = (System.Collections.IList)cfgType.GetProperty("Bindings")!.GetValue(cfg)!;

        // First-time window stub for value-type Converter (H1: must not emit value?.ToString()).
        var convEntry = Activator.CreateInstance(entryType)!;
        entryType.GetProperty("NodePath")!.SetValue(convEntry, "CountLabel");
        entryType.GetProperty("ControlType")!.SetValue(convEntry, "Label");
        entryType.GetProperty("FieldName")!.SetValue(convEntry, "_countLabel");
        entryType.GetProperty("MemberName")!.SetValue(convEntry, "Count");
        entryType.GetProperty("DataType")!.SetValue(convEntry, "int");
        entryType.GetProperty("Converter")!.SetValue(convEntry, "FormatCount");
        bindings.Add(convEntry);

        // External 1-param direct ConvertBack on first-time window (M4: must not emit CS0759 OnBindingParseError).
        var directEntry = Activator.CreateInstance(entryType)!;
        entryType.GetProperty("NodePath")!.SetValue(directEntry, "DirectInput");
        entryType.GetProperty("ControlType")!.SetValue(directEntry, "LineEdit");
        entryType.GetProperty("FieldName")!.SetValue(directEntry, "_directInput");
        entryType.GetProperty("MemberName")!.SetValue(directEntry, "DirectPrice");
        entryType.GetProperty("DataType")!.SetValue(directEntry, "int");
        entryType.GetProperty("Mode")!.SetValue(directEntry, Enum.Parse(modeType, "TwoWay"));
        entryType.GetProperty("ConvertBack")!.SetValue(directEntry, "ParseDirect");
        entryType.GetProperty("ConverterType")!.SetValue(directEntry, "Game.UI.DirectConverters");
        bindings.Add(directEntry);

        var tempRoot = Directory.CreateDirectory(Path.Combine(TestContext.CurrentContext.TestDirectory, "ob5-c-stub-" + Guid.NewGuid().ToString("N")));
        try
        {
            File.WriteAllText(Path.Combine(tempRoot.FullName, "DirectConverters.cs"), """
                namespace Game.UI
                {
                    public static class DirectConverters
                    {
                        public static int ParseDirect(string raw) => int.TryParse(raw, out var v) ? v : 0;
                    }
                }
                """);
            var run = workspaceType.GetMethod("Run")!.Invoke(null, new object?[] { tempRoot.FullName, cfg, "res://UI/Stub/StubWindow.tscn", null, true })!;
            Assert.That(run.GetType().GetProperty("Success")!.GetValue(run), Is.EqualTo(true));
            var windowManual = File.ReadAllText(Path.Combine(tempRoot.FullName, "UI", "Stub", "StubWindow.cs"));
            Assert.That(windowManual, Does.Not.Contain("OnBindingParseError"));
            Assert.That(windowManual, Does.Not.Contain("value?.ToString()"));

            const string stub = """
                using System;
                using ObFramework.Core;
                using ObFramework.Plugins.UI;
                namespace Godot
                {
                    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
                    public sealed class ExportAttribute : Attribute { }
                    public class GodotObject { }
                    public class Node : GodotObject { public T GetNodeOrNull<T>(string path) where T : Node => null; public virtual void _Ready() { } }
                    public class Control : Node { }
                    public class Label : Control { public string Text = ""; }
                    public class LineEdit : Control { public event Action<string> TextChanged; public string Text = ""; }
                }
                namespace ObFramework.Plugins.Godot.UI
                {
                    public abstract partial class AUIWindow : global::Godot.Control, IUIWindow { public abstract IArchitecture GetArchitecture(); public abstract EUILevel Level { get; } }
                    public static class GeneratedUIBindingRuntime
                    {
                        public static bool IsValid(global::Godot.GodotObject c) => c != null;
                        public static Action BindChange(global::Godot.LineEdit c, Action<string> cb) { c.TextChanged += cb; return () => c.TextChanged -= cb; }
                        public static void SetValue(global::Godot.Label c, string v) { c.Text = v; }
                        public static void SetValue(global::Godot.LineEdit c, string v) { c.Text = v; }
                        public static void Report(Exception error) => throw error;
                    }
                }
                namespace Game { public sealed class StubArch : AArchitecture<StubArch> { protected override void Init() { } } }
                """;
            var sources = Directory.EnumerateFiles(tempRoot.FullName, "*.cs", SearchOption.AllDirectories)
                .Select(File.ReadAllText).ToArray();
            BindingTestHarness.Compile("Godot", stub, sources);

            // Removing the last parsed binding leaves any hand-written hook in place.
            const string retainedHook = """
                namespace Game.UI
                {
                    public partial class StubWindow
                    {
                        partial void OnBindingParseError(string fieldName, string propertyName, object rawValue) { }
                    }
                }
                """;
            BindingTestHarness.Compile("Godot", stub, sources.Append(retainedHook).ToArray());
        }
        finally
        {
            tempRoot.Delete(recursive: true);
        }
    }
}
