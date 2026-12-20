using System.Text.Json;
using WpfStudio.Contracts;
using WpfStudio.Core.Wpf.PreviewVariants;
using Dimension = WpfStudio.Core.Wpf.PreviewVariants.PreviewVariantDimension;

namespace WpfStudio.Core.Tests.PreviewVariants;

public sealed class PreviewVariantPlanTests
{
    private static readonly string DarkPath = Path.Combine(Path.GetTempPath(), "Shop", "Themes", "Dark.xaml");
    private static readonly PreviewVariantCatalog Catalog = PreviewVariantCatalog.Create([], [new(DarkPath, "Themes/Dark.xaml")]);

    [Fact]
    public void TheFirstTimeShowsTheFourCulturesSideBySide()
    {
        var plan = PreviewVariantPlan.Create(Catalog, PreviewVariantChoices.Initial, "MainView.xaml");

        Assert.True(plan.CanRender);
        Assert.Equal((4, 1), (plan.Columns, plan.Rows));
        Assert.Equal("4 tiles across", plan.Summary);
        Assert.Equal(["en-US", "de-DE", "ar-SA", "ja-JP"], plan.Tiles.Select(tile => tile.Caption));
        Assert.Equal(["MainView - en-US.png", "MainView - de-DE.png", "MainView - ar-SA.png", "MainView - ja-JP.png"], plan.Tiles.Select(tile => tile.FileName));
        Assert.All(plan.Tiles, tile =>
        {
            Assert.Null(tile.Width);
            Assert.Equal(1, tile.Scale);
            Assert.Equal(PreviewVariantFlow.FromCulture, tile.Flow);
            Assert.Equal(PreviewVariantCatalog.AsTheApp, tile.Theme);
        });
    }

    [Fact]
    public void TilesGoAcrossThenDownInTheCatalogsOrderWithTheFixedValuesInEachCaption()
    {
        var choices = new PreviewVariantChoices(Dimension.Culture, Dimension.Theme,
        [
            new(Dimension.Culture, "en-US", ["ar-SA", "de-DE"]),
            new(Dimension.Theme, PreviewVariantCatalog.AsTheApp, ["themes/dark.xaml", PreviewVariantCatalog.AsTheApp]),
            new(Dimension.Scale, "1.5", []),
        ]);

        var plan = PreviewVariantPlan.Create(Catalog, choices, "MainView.xaml");

        Assert.Equal("4 tiles: 2 across, 2 down", plan.Summary);
        Assert.Equal(["de-DE · As the app · 150%", "ar-SA · As the app · 150%", "de-DE · Dark · 150%", "ar-SA · Dark · 150%"], plan.Tiles.Select(tile => tile.Caption));
        Assert.Equal([(0, 0), (0, 1), (1, 0), (1, 1)], plan.Tiles.Select(tile => (tile.Row, tile.Column)));
        Assert.Equal("MainView - ar-SA - Dark - 150%.png", plan.Tiles[3].FileName);

        var dark = plan.Tiles[2];
        Assert.Equal(("de-DE", "Themes/Dark.xaml", DarkPath, 1.5), (dark.Culture, dark.Theme, dark.ThemePath, dark.Scale));
        Assert.Equal(new PreviewVariantSettings("de-DE", PreviewVariantFlow.FromCulture, DarkPath, "<ResourceDictionary />", false, 1.5), dark.ToSettings("<ResourceDictionary />"));
        // The app's own look has no dictionary to send.
        Assert.Equal(new PreviewVariantSettings("de-DE", PreviewVariantFlow.FromCulture, null, null, false, 1.5), plan.Tiles[0].ToSettings("<ResourceDictionary />"));
    }

    [Fact]
    public void MoreThanTwelveTilesIsNotRendered()
    {
        var all = new PreviewVariantChoices(Dimension.Size, Dimension.Scale,
            [new(Dimension.Size, "design", [.. Catalog.Sizes.Select(value => value.Key)]), new(Dimension.Scale, "1", ["1", "1.25", "1.5", "2"])]);

        var tooMany = PreviewVariantPlan.Create(Catalog, all, "MainView.xaml");
        Assert.False(tooMany.CanRender);
        Assert.Empty(tooMany.Tiles);
        Assert.Equal(28, tooMany.Count);
        Assert.Equal("28 tiles is more than 12. Untick some values to render.", tooMany.Problem);

        var twelve = PreviewVariantPlan.Create(Catalog, all with { Axes = [new(Dimension.Size, "design", ["design", "1366x768", "420x800"]), all.Axes[1]] }, "MainView.xaml");
        Assert.True(twelve.CanRender);
        Assert.Equal(12, twelve.Tiles.Count);
        Assert.Equal("12 tiles: 3 across, 4 down", twelve.Summary);
        Assert.Equal(12, twelve.Tiles.Select(tile => tile.FileName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void ADimensionThatVariesWithNothingTickedSaysWhatToTick()
    {
        var plan = PreviewVariantPlan.Create(Catalog, new(Dimension.Theme, Dimension.Nothing, [new(Dimension.Theme, "app", [])]), "MainView.xaml");
        Assert.False(plan.CanRender);
        Assert.Equal("Tick at least one theme to render.", plan.Problem);

        var flows = PreviewVariantPlan.Create(Catalog, new(Dimension.Culture, Dimension.Flow, [new(Dimension.Flow, "culture", [])]), "MainView.xaml");
        Assert.Equal("Tick at least one flow direction to render.", flows.Problem);
        // Ticks the project no longer offers are not the user unticking everything: the first ones come back.
        var gone = PreviewVariantPlan.Create(Catalog, new(Dimension.Theme, Dimension.Nothing, [new(Dimension.Theme, "app", ["Themes/Gone.xaml"])]), "MainView.xaml");
        Assert.Equal(["en-US · As the app", "en-US · Dark"], gone.Tiles.Select(tile => tile.Caption));
    }

    [Fact]
    public void NothingAcrossAndDownIsOneTileInTheFixedValues()
    {
        var plan = PreviewVariantPlan.Create(Catalog, new(Dimension.Nothing, Dimension.Nothing,
            [new(Dimension.Culture, "ar-SA", []), new(Dimension.Flow, "ltr", []), new(Dimension.Theme, "hc", []), new(Dimension.Size, "800x600", [])]), "Orders.xaml");

        var tile = Assert.Single(plan.Tiles);
        Assert.Equal("1 tile", plan.Summary);
        Assert.Equal("800×600 · ar-SA · Left to right · High contrast", tile.Caption);
        Assert.Equal("Orders - 800x600 - ar-SA - Left to right - High contrast.png", tile.FileName);
        Assert.Equal((800d, 600d), (tile.Width!.Value, tile.Height!.Value));
        Assert.Equal(PreviewVariantFlow.LeftToRight, tile.Flow);
        Assert.True(tile.HighContrast);
        Assert.Null(tile.ToSettings("ignored").ThemeText);
    }

    [Fact]
    public void ACustomSizeIsKeptWithinWhatThePreviewCanDraw()
    {
        var choices = new PreviewVariantChoices(Dimension.Size, Dimension.Nothing, [new(Dimension.Size, "design", ["custom", "420x800", "design"])], CustomWidth: 500.4, CustomHeight: 10);

        var plan = PreviewVariantPlan.Create(Catalog, choices, "MainView.xaml");

        Assert.Equal(["Design size · en-US", "420×800 · en-US", "500×32 · en-US"], plan.Tiles.Select(tile => tile.Caption));
        Assert.Equal<(double?, double?)>([(null, null), (420d, 800d), (500d, 32d)], plan.Tiles.Select(tile => (tile.Width, tile.Height)));
        Assert.Equal("MainView - 500x32 - en-US.png", plan.Tiles[2].FileName);
        var clamped = (choices with { CustomWidth = -5, CustomHeight = 1e9 }).Normalize(Catalog);
        Assert.Equal((32d, 4096d), (clamped.CustomWidth, clamped.CustomHeight));
        Assert.Equal(1024, (choices with { CustomWidth = double.NaN }).Normalize(Catalog).CustomWidth);
    }

    [Fact]
    public void ADimensionVariedForTheFirstTimeGetsAFewValuesTicked()
    {
        var plan = PreviewVariantPlan.Create(Catalog, new(Dimension.Scale, Dimension.Flow, []), "MainView.xaml");

        Assert.Equal(["en-US · Left to right · 100%", "en-US · Left to right · 150%", "en-US · Left to right · 200%",
            "en-US · Right to left · 100%", "en-US · Right to left · 150%", "en-US · Right to left · 200%"], plan.Tiles.Select(tile => tile.Caption));
        Assert.Equal(PreviewVariantFlow.RightToLeft, plan.Tiles[3].Flow);
        Assert.Equal(2, plan.Tiles[5].Scale);
    }

    [Theory]
    [InlineData("Main", "de-DE · Dark · 150%", "Main - de-DE - Dark - 150%.png")]
    [InlineData("Main", "a/b: c?<d>|\"e\"*", "Main - a_b_ c__d___e__.png")]
    [InlineData("", "CON", "_CON.png")]
    [InlineData("", "nul.txt", "_nul.txt.png")]
    [InlineData("Main", "ends with dots...", "Main - ends with dots.png")]
    [InlineData("Main", "1920×1080 · en-US", "Main - 1920x1080 - en-US.png")]
    public void FileNamesAreSafeOnWindows(string view, string caption, string expected) =>
        Assert.Equal(expected, PreviewVariantPlan.FileName(view, caption, new HashSet<string>(StringComparer.OrdinalIgnoreCase)));

    [Fact]
    public void FileNamesDifferInMoreThanLetterCaseAndStayShort()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Main - de-DE.png", PreviewVariantPlan.FileName("Main", "de-DE", names));
        Assert.Equal("Main - DE-de (2).png", PreviewVariantPlan.FileName("Main", "DE-de", names));
        Assert.Equal("Main - de-DE (3).png", PreviewVariantPlan.FileName("Main", "de-DE", names));

        string longName = PreviewVariantPlan.FileName("Main", new string('a', 200), names);
        Assert.True(longName.Length <= 80 + ".png".Length, longName);
    }

    [Fact]
    public void RememberedChoicesForgetWhatTheProjectNoLongerHas()
    {
        var remembered = new PreviewVariantChoices(Dimension.Theme, Dimension.Theme,
        [
            new(Dimension.Theme, "Themes/Gone.xaml", ["Themes/Gone.xaml", "THEMES/DARK.XAML"]),
            new(Dimension.Culture, "xx-nope", ["xx-nope", "de-DE"]),
        ]);

        var normalized = remembered.Normalize(Catalog);

        Assert.Equal((Dimension.Theme, Dimension.Nothing), (normalized.Across, normalized.Down));
        Assert.Equal(PreviewVariantCatalog.Dimensions, normalized.Axes.Select(axis => axis.Dimension));
        Assert.Equal(PreviewVariantCatalog.AsTheApp, normalized.AxisOf(Dimension.Theme)!.Fixed);
        Assert.Equal(["Themes/Dark.xaml"], normalized.AxisOf(Dimension.Theme)!.Ticked);
        Assert.Equal("en-US", normalized.AxisOf(Dimension.Culture)!.Fixed);
        Assert.Equal(["de-DE"], normalized.AxisOf(Dimension.Culture)!.Ticked);
        Assert.Equal(Catalog.DefaultTicked(Dimension.Size), normalized.AxisOf(Dimension.Size)!.Ticked);
        Assert.Equal(Dimension.Culture, (remembered with { Across = (Dimension)42 }).Normalize(Catalog).Across);
    }

    [Fact]
    public async Task ChoicesSurviveTheWorkspaceStateStore()
    {
        string root = Path.Combine(Path.GetTempPath(), "WpfStudio-PreviewVariants-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new WorkspaceStateStore<PreviewVariantChoices>("preview-variants", root);
            var choices = new PreviewVariantChoices(Dimension.Theme, Dimension.Scale,
                [new(Dimension.Theme, "Themes/Dark.xaml", ["app", "Themes/Dark.xaml", "hc"]), new(Dimension.Scale, "1", ["1", "2"])], 640, 480).Normalize(Catalog);

            await store.SaveAsync(Path.Combine(root, "Shop.sln"), [choices]);
            var loaded = Assert.Single(await store.LoadAsync(Path.Combine(root, "Shop.sln")));

            Assert.Equal((choices.Across, choices.Down, choices.CustomWidth, choices.CustomHeight), (loaded.Across, loaded.Down, loaded.CustomWidth, loaded.CustomHeight));
            Assert.Equal(choices.Axes.Select(Describe), loaded.Axes.Select(Describe));
            Assert.Equal(PreviewVariantPlan.Create(Catalog, choices, "View.xaml").Tiles, PreviewVariantPlan.Create(Catalog, loaded, "View.xaml").Tiles);
            Assert.Empty(await store.LoadAsync(Path.Combine(root, "Other.sln")));

            // Dimensions are written by name, so a file stays readable if the list ever grows.
            string json = await File.ReadAllTextAsync(Directory.GetFiles(Path.Combine(root, "preview-variants")).Single());
            using var document = JsonDocument.Parse(json);
            Assert.Equal("Theme", document.RootElement[0].GetProperty("Across").GetString());
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static string Describe(PreviewVariantAxis axis) => $"{axis.Dimension}|{axis.Fixed}|{string.Join(",", axis.Ticked)}";
}
