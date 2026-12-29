using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ObFramework.Cli.Commands.Plugin;
using ObFramework.Core.Plugins.Ini;

namespace ObFramework.Test.Core.Plugins;

[TestFixture]
public sealed class RequirementTests
{
    [TestCase(null, "Optional")]
    [TestCase("false", "Optional")]
    [TestCase("true", "Runtime")]
    [TestCase("\"Optional\"", "Optional")]
    [TestCase("\"Editor\"", "Editor")]
    [TestCase("\"Runtime\"", "Runtime")]
    public void ParseAndWriteCanonicalLevel(string? value, string expected)
    {
        var manifest = Parse(value);
        Assert.That(manifest.Required.ToString(), Is.EqualTo(expected));
        var json = JObject.Parse(JsonConvert.SerializeObject(manifest, new Newtonsoft.Json.Converters.StringEnumConverter()));
        Assert.That(json[nameof(PluginManifest.Required)]!.Type, Is.EqualTo(JTokenType.String));
        Assert.That((string?)json[nameof(PluginManifest.Required)], Is.EqualTo(expected));
        Assert.That(PluginCatalog.ParseManifest(json.ToString(), "roundtrip").Required, Is.EqualTo(manifest.Required));
    }

    [TestCase("null")]
    [TestCase("0")]
    [TestCase("1")]
    [TestCase("\"true\"")]
    [TestCase("\"1\"")]
    [TestCase("\"Editor, Runtime\"")]
    [TestCase("\"unknown\"")]
    [TestCase("{}")]
    [TestCase("[]")]
    public void InvalidLevelReportsSourceAndExpectedValues(string value)
    {
        Assert.That(() => Parse(value), Throws.TypeOf<FormatException>()
            .With.Message.Contains("manifest-path").And.Message.Contains("Optional, Editor, Runtime"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void LegacyBooleanAssignmentsUseSameLevel(bool required)
    {
        var manifest = new PluginManifest { Required = required };
        bool legacyValue = manifest.Required;
        Assert.That(legacyValue, Is.EqualTo(required));
        Assert.That(required && manifest.Required, Is.EqualTo(required));
        Assert.That(!required || manifest.Required, Is.True);
        Assert.That(manifest.Required == true, Is.EqualTo(required));
        Assert.That(manifest.Required, Is.EqualTo(required ? PluginRequirement.Runtime : PluginRequirement.Optional));
    }

    [Test]
    public void LegacyDevelopmentChecksTreatEditorAsRequired()
    {
        var manifest = new PluginManifest { Required = PluginRequirement.Editor };
        Assert.That(manifest.Required == true, Is.True);
        Assert.That(false != manifest.Required, Is.True);
        Assert.That(manifest.Required, Is.Not.EqualTo(PluginRequirement.Runtime));
    }

    private static PluginManifest Parse(string? value)
    {
        var field = value == null ? "" : ",\"required\":" + value;
        return PluginCatalog.ParseManifest("{\"id\":\"demo\",\"entryType\":\"Demo\",\"payloadType\":\"SourceCode\"" + field + "}", "manifest-path");
    }
}
