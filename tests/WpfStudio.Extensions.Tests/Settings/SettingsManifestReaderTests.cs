using System.Text;
using WpfStudio.Extensions.Settings;

namespace WpfStudio.Extensions.Tests.Settings;

public sealed class SettingsManifestReaderTests
{
    [Fact]
    public void ReadSettingsStandInTheClosestCategory()
    {
        var categories = SettingsManifestReader.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Host", "Data", "settings.json")));

        Assert.Equal(["tools.sample", "tools.sample.colors"], categories.Select(category => category.Id).Order());
        var sample = categories.Single(category => category.Id == "tools.sample");
        Assert.Equal("Sample Settings", sample.Title);
        Assert.Equal(["Loud", "Size", "Words"], sample.Settings.Select(setting => setting.Title));
    }

    [Fact]
    public void ReadSettingHasItsKindAndLimits()
    {
        var size = ReadOne("""{ "type": "integer", "default": 4, "minimum": 1, "maximum": 8, "description": "How big." }""");

        Assert.Equal(SettingKind.Whole, size.Kind);
        Assert.Equal("4", size.Default);
        Assert.Equal((1, 8), (size.Minimum, size.Maximum));
        Assert.Equal("How big.", size.Detail);
    }

    [Theory]
    [InlineData("""{ "type": "boolean" }""", "false")]
    [InlineData("""{ "type": "string" }""", "\"\"")]
    [InlineData("""{ "type": "number" }""", "0")]
    [InlineData("""{ "type": "array" }""", "null")]
    public void ReadSettingWithoutDefaultIsEmpty(string setting, string expected) => Assert.Equal(expected, ReadOne(setting).Default);

    [Fact]
    public void ReadTextFromResourcesIsReplacedByTheName()
    {
        var setting = ReadOne("""{ "type": "string", "title": "@Title;{11111111-2222-3333-4444-555555555555}" }""");

        Assert.Equal("item", setting.Title);
    }

    [Theory]
    [InlineData("""[ "Red", "Blue" ]""", new[] { "Red", "Blue" })]
    [InlineData("""[ "Red" ]""", new[] { "r", "b" })]
    [InlineData("""[ "Same", "Same" ]""", new[] { "r", "b" })]
    public void ReadChoicesAreNamedWhenEachHasAName(string names, string[] expected)
    {
        var setting = ReadOne($$"""{ "type": "string", "enum": [ "r", "b" ], "enumItemLabels": {{names}} }""");

        Assert.Equal(expected, setting.Choices.Select(choice => choice.Title));
        Assert.Equal(["\"r\"", "\"b\""], setting.Choices.Select(choice => choice.Value));
    }

    private static DeclaredSetting ReadOne(string setting) =>
        Assert.Single(Assert.Single(SettingsManifestReader.Read(Encoding.UTF8.GetBytes($$"""{ "properties": { "sample.item": {{setting}} } }"""))).Settings);
}
