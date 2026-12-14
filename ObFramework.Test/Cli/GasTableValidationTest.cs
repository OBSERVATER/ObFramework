using Newtonsoft.Json.Linq;
using ObFramework.Cli.Commands.Config;
using ObFramework.Cli.Commands.Table;
using ObFramework.Plugins.Core.GAS.Config;
using ObFramework.Plugins.Core.GAS.GameplayEffect.Components;

namespace ObFramework.Test.Cli;

[TestFixture]
public class GasTableValidationTest
{
    [TestCase("wrong-link", "Ability.xlsx/Abilities row 1 id=2001 field=effectId")]
    [TestCase("duplicate", "Effect.xlsx/Components row 2 effectId=1001 field=type")]
    [TestCase("phase", "Effect.xlsx/Components row 1 effectId=1001 field=periodic")]
    public void ValidationUsesProjectRulesAndReportsTableLocations(string failure, string location)
    {
        using var fixture = new TableFixture(failure);
        var error = Assert.Throws<SetupConfigException>(() =>
            GasTableExport.Prepare(fixture.Path, fixture.Path, fixture.Path, false, false, new Rules()));
        Assert.That(error!.Message, Does.Contain(location));
    }

    [Test]
    public void RegisteredComponentUsesTheExistingStarterColumns()
    {
        using var fixture = new TableFixture("");
        var files = GasTableExport.Prepare(fixture.Path, fixture.Path, fixture.Path, true, true, new Rules());
        var keys = files.Single(file => file.Name == "CombatAttributes.cs").Content;
        var effects = JArray.Parse(files.Single(file => file.Name == "GasEffects.json").Content);
        Assert.That(files, Has.Count.EqualTo(4));
        Assert.That(keys, Does.Contain("AttributeKey<float> @Health"));
        Assert.That((string?)effects[0]["Components"]![0]!["Type"], Is.EqualTo("Damage"));
    }

    public sealed class Rules : IGASConfigRegistrar
    {
        public void Register(GASConfigLibrary library)
        {
            library.RegisterComponent("Damage", data => new BaseComponent(
                library.GetAttribute((string)data["Attribute"]!),
                (float)data["Value"]!,
                (bool)data["Periodic"]!));
            library.RegisterValidator((effects, abilities) =>
            {
                var effectId = (int)abilities[2001].Parameters["EffectId"]!;
                if (effectId != 1001)
                    throw new GASConfigException(GASConfigTable.Ability, 2001, "EffectId", "Use the damage effect.");
                if (effects[effectId].Components.Length > 1)
                    throw new GASConfigException(GASConfigTable.Component, effectId, "Type", "Duplicate damage.", componentIndex: 1);
            });
        }
    }

    private sealed class TableFixture : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("gas-table-validation-");
        public string Path => _root.FullName;

        public TableFixture(string failure)
        {
            var component = new JObject { ["effectId"] = 1001, ["type"] = "Damage", ["attribute"] = "Health",
                ["value"] = -20, ["periodic"] = failure == "phase" };
            var components = new JArray(component);
            if (failure == "duplicate")
                components.Add(component.DeepClone());
            Write("attributes", """[{"key":"Health","comment":"Health points"}]""");
            Write("effects", """
                [{"id":1001,"name":"Damage","durationType":"Instant","durationTicks":0,"periodTicks":0},
                 {"id":1002,"name":"Sell","durationType":"Instant","durationTicks":0,"periodTicks":0}]
                """);
            Write("components", components.ToString());
            Write("abilities", new JArray(new JObject
            {
                ["id"] = 2001, ["name"] = "Attack", ["effectId"] = failure == "wrong-link" ? 1002 : 1001,
                ["commitEffectId"] = 0
            }).ToString());
        }

        private void Write(string name, string json) => File.WriteAllText(System.IO.Path.Combine(Path, name + ".json"), json);
        public void Dispose() => _root.Delete(recursive: true);
    }
}
