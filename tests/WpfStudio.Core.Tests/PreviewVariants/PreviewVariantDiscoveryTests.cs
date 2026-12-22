using WpfStudio.Core.Wpf.PreviewVariants;

namespace WpfStudio.Core.Tests.PreviewVariants;

public sealed class PreviewVariantDiscoveryTests
{
    private const string Dictionary = """<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><SolidColorBrush x:Key="Accent" Color="Teal" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" /></ResourceDictionary>""";
    private const string View = """<UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Grid /></UserControl>""";

    [Fact]
    public void CulturesComeFromResxNamesAndSatelliteFolders()
    {
        string[] resx = [@"Properties\Resources.resx", "Strings.de.resx", "Strings.de-de.resx", "Form1.Designer.resx", "Strings.zz-nope.resx", "Labels.ja-JP.resx", "Strings.DE.resx"];
        var cultures = PreviewVariantDiscovery.Cultures(resx, ["fr", "fr-fr", "runtimes", "x64", "de"]);

        Assert.Equal(["de", "de-DE", "fr", "fr-FR", "ja-JP"], cultures.Select(culture => culture.Name));
        Assert.All(cultures, culture => Assert.True(culture.FromProject));
    }

    [Fact]
    public void ASatelliteFolderCountsOnlyWhenItHoldsSatelliteAssemblies()
    {
        string output = NewFolder();
        try
        {
            Write(output, "de/App.resources.dll", "");
            Write(output, "ja-JP/App.resources.dll", "");
            Write(output, "es/readme.txt", "");
            Write(output, "runtimes/win/lib/App.resources.dll", "");
            Write(output, "App.dll", "");

            Assert.Equal(["de", "ja-JP"], PreviewVariantDiscovery.SatelliteCultures(output).Order(StringComparer.Ordinal));
            Assert.Empty(PreviewVariantDiscovery.SatelliteCultures(Path.Combine(output, "missing")));
        }
        finally
        {
            Directory.Delete(output, true);
        }
    }

    [Theory]
    [InlineData("Themes/Blue.xaml", true)]
    [InlineData(@"Assets\Theme\Blue.xaml", true)]
    [InlineData("Styles/DarkTheme.xaml", true)]
    [InlineData("Colors.Light.xaml", true)]
    [InlineData("Brushes_dark.xaml", true)]
    [InlineData("DARKMode.xaml", true)]
    [InlineData("HighContrast.xaml", true)]
    [InlineData("High-Contrast.xaml", true)]
    [InlineData("Highlight.xaml", false)]
    [InlineData("Delighted.xaml", false)]
    [InlineData("Darkroom.xaml", false)]
    [InlineData("Views/MainWindow.xaml", false)]
    [InlineData("Themes.xaml", true)]
    [InlineData("", false)]
    public void APathLooksLikeAThemeByItsFolderOrItsWords(string path, bool expected) =>
        Assert.Equal(expected, PreviewVariantDiscovery.LooksLikeTheme(path));

    [Fact]
    public void OnlyAWpfResourceDictionaryIsATheme()
    {
        Assert.True(PreviewVariantDiscovery.IsResourceDictionary(Dictionary));
        Assert.True(PreviewVariantDiscovery.IsResourceDictionary("<?xml version=\"1.0\"?>\n<!-- colours -->\n" + Dictionary));
        Assert.False(PreviewVariantDiscovery.IsResourceDictionary(View));
        Assert.False(PreviewVariantDiscovery.IsResourceDictionary("<ResourceDictionary xmlns=\"urn:other\" />"));
        Assert.False(PreviewVariantDiscovery.IsResourceDictionary("<ResourceDictionary"));
        Assert.False(PreviewVariantDiscovery.IsResourceDictionary(""));
    }

    [Fact]
    public void AScanFindsResxCulturesAndThemesButSkipsBuildOutputAndHiddenFolders()
    {
        string project = NewFolder();
        string output = Path.Combine(project, "bin", "Debug", "net10.0-windows");
        try
        {
            Write(project, "Strings.resx", "<root />");
            Write(project, "Strings.de.resx", "<root />");
            Write(project, "Properties/Resources.ja-JP.resx", "<root />");
            Write(project, "Form1.Designer.resx", "<root />");
            Write(project, "Themes/Dark.xaml", Dictionary);
            Write(project, "Themes/Notes.txt", "dark");
            Write(project, "Themes/Open.xaml", View);
            Write(project, "Colors.Light.xaml", Dictionary);
            Write(project, "Views/DarkView.xaml", View);
            Write(project, "Views/OrdersView.xaml", Dictionary);
            Write(project, "obj/Themes/Light.xaml", Dictionary);
            Write(project, "obj/Strings.ar.resx", "<root />");
            Write(project, ".vs/Themes/Light.xaml", Dictionary);
            Write(output, "Themes/Dark.xaml", Dictionary);
            Write(output, "fr/App.resources.dll", "");
            // An open editor's text wins over the file on disk.
            var open = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Path.GetFullPath(Path.Combine(project, "Themes", "Open.xaml"))] = Dictionary };

            var scan = PreviewVariantDiscovery.Scan(project, output, open);

            Assert.Equal(["de", "fr", "ja-JP"], scan.Cultures.Select(culture => culture.Name));
            Assert.Equal(["Colors.Light.xaml", "Themes/Dark.xaml", "Themes/Open.xaml"], scan.Themes.Select(theme => theme.RelativePath).Order(StringComparer.Ordinal));
            Assert.All(scan.Themes, theme => Assert.Equal(Path.GetFullPath(Path.Combine(project, theme.RelativePath)), theme.Path));
        }
        finally
        {
            Directory.Delete(project, true);
        }
    }

    [Fact]
    public void AScanOfAMissingFolderFindsNothingAndACancelledScanStops()
    {
        string project = NewFolder();
        try
        {
            var empty = PreviewVariantDiscovery.Scan(Path.Combine(project, "missing"), null);
            Assert.Empty(empty.Cultures);
            Assert.Empty(empty.Themes);

            Write(project, "Themes/Dark.xaml", Dictionary);
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.Throws<OperationCanceledException>(() => PreviewVariantDiscovery.Scan(project, null, null, cancelled.Token));
        }
        finally
        {
            Directory.Delete(project, true);
        }
    }

    [Fact]
    public void TheCatalogPutsTheProjectsCulturesFirstAndEndsThemesWithHighContrast()
    {
        string root = Path.Combine(Path.GetTempPath(), "Shop");
        var catalog = PreviewVariantCatalog.Create(
            [new("fr", FromProject: true), new("de-DE", FromProject: true)],
            [new(Path.Combine(root, "Themes", "Dark.xaml"), "Themes/Dark.xaml"), new(Path.Combine(root, "Legacy", "Dark.xaml"), "Legacy/Dark.xaml"),
             new(Path.Combine(root, "Colors.Light.xaml"), "Colors.Light.xaml"), new(Path.Combine(root, "Themes", "dark.xaml"), "themes/dark.xaml")]);

        Assert.Equal(["de-DE", "fr", "en-US", "ar-SA", "ja-JP"], catalog.Cultures.Select(value => value.Key));
        Assert.StartsWith("de-DE · ", catalog.Cultures[0].Label, StringComparison.Ordinal);
        Assert.Equal("de-DE", catalog.Cultures[0].Caption);

        Assert.Equal([PreviewVariantCatalog.AsTheApp, "Colors.Light.xaml", "Legacy/Dark.xaml", "Themes/Dark.xaml", PreviewVariantCatalog.HighContrast],
            catalog.Themes.Select(value => value.Key));
        // Two dictionaries named Dark are told apart by their folders; a unique name is enough on its own.
        Assert.Equal(["As the app", "Colors.Light", "Legacy/Dark", "Themes/Dark", "High contrast"], catalog.Themes.Select(value => value.Caption));
        Assert.Equal(Path.Combine(root, "Themes", "Dark.xaml"), catalog.Find(PreviewVariantDimension.Theme, "themes/dark.xaml")!.Path);
        Assert.Null(catalog.Themes[^1].Path);

        Assert.Equal("en-US", catalog.DefaultKey(PreviewVariantDimension.Culture));
        Assert.Equal(["en-US", "de-DE", "fr", "ar-SA"], catalog.DefaultTicked(PreviewVariantDimension.Culture));
        Assert.Equal([PreviewVariantCatalog.AsTheApp, "Colors.Light.xaml", "Legacy/Dark.xaml", "Themes/Dark.xaml"], catalog.DefaultTicked(PreviewVariantDimension.Theme));
    }

    [Fact]
    public void SizesScalesAndFlowsAreFixedLists()
    {
        var catalog = PreviewVariantCatalog.Create([], []);
        Assert.Equal(["design", "1920x1080", "1366x768", "1280x720", "800x600", "420x800", "custom"], catalog.Sizes.Select(value => value.Key));
        Assert.Equal("420 × 800 (narrow)", catalog.Find(PreviewVariantDimension.Size, "420x800")!.Label);
        Assert.Equal(["100%", "125%", "150%", "200%"], catalog.Scales.Select(value => value.Label));
        Assert.Equal(["From culture", "Left to right", "Right to left"], catalog.Flows.Select(value => value.Label));
        Assert.Equal(["en-US", "de-DE", "ar-SA", "ja-JP"], catalog.Cultures.Select(value => value.Key));
        Assert.Equal((1366d, 768d), PreviewVariantCatalog.ParseSize("1366x768")!.Value);
        Assert.Null(PreviewVariantCatalog.ParseSize(PreviewVariantCatalog.DesignSize));
    }

    private static string NewFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "WpfStudio-PreviewVariants-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void Write(string root, string relative, string text)
    {
        string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
