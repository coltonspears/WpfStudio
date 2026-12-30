using System.Windows.Media;
using WpfStudio.App.Features.EditorFonts;
using WpfStudio.App.Services;
using WpfStudio.Core;

namespace WpfStudio.Shell.Tests;

public sealed class EditorFontTests
{
    private static readonly Lazy<FontListing> Installed = new(InstalledFonts.Read);

    [Fact]
    public void ReadEveryFamilyIsListed()
    {
        var names = Installed.Value.ByName;

        Assert.All(Fonts.SystemFontFamilies, family => Assert.True(names.ContainsKey(family.Source), family.Source));
    }

    [Fact]
    public void ReadFixedWidthFontsComeFirst()
    {
        var widths = Installed.Value.Choices.Select(choice => choice.Width).ToList();

        Assert.Equal(widths.Order(), widths);
        Assert.Equal(FontWidth.Fixed, Installed.Value.ByName["Consolas"].Width);
        Assert.Equal(FontWidth.Proportional, Installed.Value.ByName["Segoe UI"].Width);
    }

    [Fact]
    public void ReadWeightsAreTheOnesTheFontHas()
    {
        Assert.Equal([400, 700], Installed.Value.ByName["Consolas"].Weights);
        Assert.Contains(300, Installed.Value.ByName["Segoe UI"].Weights);
    }

    [Fact]
    public void ReadNameOfASingleFaceIsKnown() =>
        Assert.Equal([300], Installed.Value.ByName["Segoe UI Light"].Weights);

    [Theory]
    [InlineData("Consolas", false)]
    [InlineData("Calibri", true)]
    public void HasLigaturesTellsFontsApart(string font, bool expected) =>
        Assert.Equal(expected, LigatureDetector.HasLigatures(new FontFamily(font)));

    [Fact]
    public void CreateUnchangedSpacingGivesTheFontItself()
    {
        var font = new FontFamily("Consolas");

        Assert.Same(font, LineSpacedFont.Create(font, LineSpacedFont.Unchanged));
    }

    [Theory]
    [InlineData(150)]
    [InlineData(90)]
    public void CreateOtherSpacingKeepsTheTextInTheMiddle(int percent)
    {
        var font = new FontFamily("Consolas");

        var spaced = LineSpacedFont.Create(font, percent);

        Assert.Equal(font.LineSpacing * percent / 100, spaced.LineSpacing, 6);
        Assert.Equal(font.Baseline - font.LineSpacing / 2, spaced.Baseline - spaced.LineSpacing / 2, 6);
    }

    [Theory]
    [InlineData(10, 90)]
    [InlineData(120, 120)]
    [InlineData(900, 200)]
    public void LineSpacingPercentStaysInRange(int asked, int expected)
    {
        var preferences = new EditorPreferences(new FontCatalog()) { LineSpacingPercent = asked };

        Assert.Equal(expected, preferences.LineSpacingPercent);
    }

    [Fact]
    public void EditorLineFontIsKeptWhenAnotherSettingChanges()
    {
        var preferences = new EditorPreferences(new FontCatalog()) { LineSpacingPercent = 150 };
        var font = preferences.EditorLineFont;

        preferences.WordWrap = true;

        Assert.Same(font, preferences.EditorLineFont);
    }

    [Fact]
    public void FontWeightChoicesKeepTheWeightInUse()
    {
        var preferences = new EditorPreferences(new FontCatalog()) { FontWeight = 350 };

        Assert.Contains(new FontWeightChoice(350), preferences.FontWeightChoices);
    }

    [Fact]
    public void ToSettingsCarriesTheFontSettings()
    {
        var saved = new EditorSettings
        {
            FontWeight = 300,
            ShouldDrawLigatures = false,
            LineSpacingPercent = 130,
            ShouldHideDocumentation = true,
        };

        var preferences = new EditorPreferences(new FontCatalog());
        preferences.Load(saved);

        Assert.Equal(saved, preferences.ToSettings());
    }
}
