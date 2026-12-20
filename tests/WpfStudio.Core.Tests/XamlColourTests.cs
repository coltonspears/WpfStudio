using System.Globalization;
using WpfStudio.Contracts;
using WpfStudio.Core.Text.XamlColours;
using WpfStudio.Core.Wpf;

namespace WpfStudio.Core.Tests;

/// <summary>Colour literals, their forms, and the colour values found in XAML text: what the editor's swatches and picker stand on.</summary>
public sealed class XamlColourTests
{
    private static XamlColour Argb(uint value) => XamlColour.FromArgb(value);

    private static IReadOnlyList<XamlColourToken> ScanAll(string text) => XamlColourScanner.Scan(text, 0, text.Length);

    [Theory]
    [InlineData("#F00", 0xFFFF0000u, XamlColourForm.Hex3)]
    [InlineData("#8F00", 0x88FF0000u, XamlColourForm.Hex4)]
    [InlineData("#2D7DD2", 0xFF2D7DD2u, XamlColourForm.Hex6)]
    [InlineData("#802D7DD2", 0x802D7DD2u, XamlColourForm.Hex8)]
    [InlineData("  #2d7dD2 ", 0xFF2D7DD2u, XamlColourForm.Hex6)]
    [InlineData("Red", 0xFFFF0000u, XamlColourForm.Named)]
    [InlineData("cornflowerblue", 0xFF6495EDu, XamlColourForm.Named)]
    [InlineData("Transparent", 0x00FFFFFFu, XamlColourForm.Named)]
    [InlineData("sc#1, 1, 0, 0", 0xFFFF0000u, XamlColourForm.ScRgb)]
    [InlineData("sc#0.5 0 0 1", 0x7F0000FFu, XamlColourForm.ScRgb)]
    [InlineData("sc#1,0.2140,0.2140,0.2140", 0xFF7F7F7Fu, XamlColourForm.ScRgb)]
    public void LiteralsParseAsWpfReadsThem(string text, uint argb, XamlColourForm form)
    {
        Assert.True(XamlColourFormat.TryParse(text, out var literal));
        Assert.Equal(Argb(argb), literal.Colour);
        Assert.Equal(form, literal.Form);
    }

    [Theory]
    [InlineData("#1")]
    [InlineData("#12345")]
    [InlineData("#GGG")]
    [InlineData("")]
    [InlineData("Redish")]
    [InlineData("sc#1,2")]
    [InlineData("{StaticResource Accent}")]
    public void NonColoursDoNotParse(string text) => Assert.False(XamlColourFormat.TryParse(text, out _));

    [Fact]
    public void ScRgbIsReadTheSameInEveryCulture()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.True(XamlColourFormat.TryParse("sc#0.5, 1, 0, 0", out var literal));
            Assert.Equal(Argb(0x7FFF0000), literal.Colour);
            Assert.StartsWith("sc#0.498", XamlColourFormat.Format(Argb(0x7FFF0000), literal), StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void TheNamedColoursAreWpfsOwn() => Assert.Equal(141, XamlColourNames.Count);

    [Theory]
    [InlineData("#f00", 0xFF00FF00u, "#0f0")]
    [InlineData("#F00", 0xFF123456u, "#123456")]
    [InlineData("#F00", 0x8800FF00u, "#80F0")]
    [InlineData("#F00", 0x80123456u, "#80123456")]
    [InlineData("#8F00", 0xFF00FF00u, "#F0F0")]
    [InlineData("#8f00", 0x80123456u, "#80123456")]
    [InlineData("#2d7dd2", 0xFF112233u, "#112233")]
    [InlineData("#2D7DD2", 0x80112233u, "#80112233")]
    [InlineData("#FF2D7DD2", 0xFF112233u, "#FF112233")]
    [InlineData("#ff2d7dd2", 0xFFAABBCCu, "#ffaabbcc")]
    [InlineData("Red", 0xFF00FF00u, "#00FF00")]
    [InlineData("red", 0x8000FF00u, "#8000FF00")]
    public void AChangedColourKeepsTheOriginalsForm(string original, uint colour, string expected)
    {
        Assert.True(XamlColourFormat.TryParse(original, out var literal));
        Assert.Equal(expected, XamlColourFormat.Format(Argb(colour), literal));
    }

    [Fact]
    public void ScRgbRoundTripsThroughItsOwnForm()
    {
        Assert.True(XamlColourFormat.TryParse("sc#1, 0, 0, 0", out var literal));
        foreach (var colour in new[] { Argb(0xFF2D7DD2), Argb(0x80010203), Argb(0xFFFFFFFF), Argb(0x00000000) })
        {
            var written = XamlColourFormat.Format(colour, literal);
            Assert.StartsWith("sc#", written, StringComparison.Ordinal);
            Assert.True(XamlColourFormat.TryParse(written, out var back));
            Assert.Equal(colour with { A = back.Colour.A }, back.Colour);
            Assert.InRange(Math.Abs(colour.A - back.Colour.A), 0, 1);
        }
    }

    [Theory]
    [InlineData(0xFFFF0000u, 0, 1, 1)]
    [InlineData(0xFF00FF00u, 120, 1, 1)]
    [InlineData(0xFF0000FFu, 240, 1, 1)]
    [InlineData(0xFF808080u, 0, 0, 0.50196)]
    [InlineData(0x80000000u, 0, 0, 0)]
    public void HsvConvertsBothWays(uint argb, double hue, double saturation, double value)
    {
        var hsv = XamlColourHsv.From(Argb(argb));
        Assert.Equal(hue, hsv.Hue, 3);
        Assert.Equal(saturation, hsv.Saturation, 3);
        Assert.Equal(value, hsv.Value, 3);
        Assert.Equal(Argb(argb), hsv.ToColour());
    }

    [Fact]
    public void EveryByteColourSurvivesHsv()
    {
        for (int r = 0; r < 256; r += 15)
            for (int g = 0; g < 256; g += 17)
                for (int b = 0; b < 256; b += 13)
                {
                    var colour = new XamlColour(200, (byte)r, (byte)g, (byte)b);
                    Assert.Equal(colour, XamlColourHsv.From(colour).ToColour());
                }
    }

    [Fact]
    public void LiteralsInColourPropertiesAreFound()
    {
        const string text = """
            <Grid Background="#FF2D7DD2">
              <Border BorderBrush="red" TextElement.Foreground="#abc" Fill="#8abc">
                <GradientStop Color="CornflowerBlue" Offset="0.5"/>
                <SolidColorBrush Color='#80FFFFFF'/>
              </Border>
            </Grid>
            """;
        var tokens = ScanAll(text);
        Assert.Equal(["#FF2D7DD2", "red", "#abc", "#8abc", "CornflowerBlue", "#80FFFFFF"], tokens.Select(token => token.Text));
        Assert.All(tokens, token => Assert.Equal(token.Text, text.Substring(token.Start, token.Length)));
        Assert.Equal(Argb(0xFFAABBCC), tokens[2].Literal!.Colour);
        Assert.True(tokens[2].Literal!.LowerCase);
        Assert.Equal([false, false, false, false, true, true], tokens.Select(token => token.IsColorTyped));
    }

    [Fact]
    public void NonColourAttributesAndTextAreIgnored()
    {
        const string text = """<TextBlock Text="#1" x:Uid="#FFF" Tag="#FF0000" Name="Red" Stretch="Fill" Margin="#123">Red #FF0000</TextBlock>""";
        Assert.Empty(ScanAll(text));
    }

    [Fact]
    public void CommentsAndCDataAreIgnored()
    {
        const string text = """
            <Grid>
              <!-- <Border Background="Red"/> -->
              <x:Code><![CDATA[ var b = "<Border Background=\"Blue\"/>"; ]]></x:Code>
              <Border Background="Green"/>
            </Grid>
            """;
        Assert.Equal(["Green"], ScanAll(text).Select(token => token.Text));
    }

    [Fact]
    public void ResourceReferencesAreFoundAndOtherMarkupIsNot()
    {
        const string text = """<Border Background="{StaticResource AccentBrush}" BorderBrush="{DynamicResource ResourceKey=Edge}" Foreground="{Binding Fore}" OpacityMask="{}#FF0000" Fill="{x:Static SystemColors.WindowBrush}"/>""";
        var tokens = ScanAll(text);
        Assert.Equal(2, tokens.Count);
        Assert.Equal(("AccentBrush", false), (tokens[0].ResourceKey, tokens[0].IsDynamic));
        Assert.Equal(("Edge", true), (tokens[1].ResourceKey, tokens[1].IsDynamic));
        Assert.Equal("AccentBrush", text.Substring(tokens[0].KeyStart, "AccentBrush".Length));
        Assert.Equal("Edge", text.Substring(tokens[1].KeyStart, "Edge".Length));
    }

    [Fact]
    public void SettersColourElementsAndPropertyElementsAreFound()
    {
        const string text = """
            <Style>
              <Setter Value="#FF0000" Property="Background"/>
              <Setter Property="Width" Value="#FF0000"/>
              <Setter Property="Border.BorderBrush" Value="{StaticResource Edge}"/>
            </Style>
            <Color x:Key="Accent">#FF2D7DD2</Color>
            <Border.Background> Red </Border.Background>
            <sys:String x:Key="Name">Red</sys:String>
            """;
        var tokens = ScanAll(text);
        Assert.Equal(["#FF0000", "{StaticResource Edge}", "#FF2D7DD2", "Red"], tokens.Select(token => token.Text));
        Assert.True(tokens[2].IsColorTyped);
        Assert.False(tokens[2].IsAttribute);
        Assert.False(tokens[3].IsAttribute);
    }

    [Fact]
    public void OnlyTheRangeIsReportedButCommentsBeforeItStillCount()
    {
        var lines = Enumerable.Range(0, 200).Select(number => $"<Border Background=\"#{number % 10}{number % 10}{number % 10}\"/>").ToList();
        lines.Insert(100, "<!--");
        lines.Insert(110, "-->");
        var text = string.Join("\n", lines);
        int from = text.IndexOf("<!--", StringComparison.Ordinal) + 5, to = text.Length;
        var tokens = XamlColourScanner.Scan(text, from, to);
        Assert.All(tokens, token => Assert.True(token.End > from));
        Assert.Equal(200 - 100 - 9, tokens.Count); // Lines after the comment's end only.
    }

    [Fact]
    public void UnfinishedTextIsReadForgivingly()
    {
        Assert.Equal(["Red"], ScanAll("<Grid Background=\"Red\"><Border Background=\"Bl").Select(token => token.Text).Take(1));
        Assert.Empty(ScanAll("<Border Background="));
        Assert.Empty(ScanAll("<!-- <Border Background=\"Red\"/>"));
    }

    [Fact]
    public void AFileOverOneMegabyteGetsNothing()
    {
        var line = "<Border Background=\"#FF0000\"/>\n";
        var text = string.Concat(Enumerable.Repeat(line, 2 * 1024 * 1024 / line.Length + 1));
        Assert.True(text.Length > 2 * 1000 * 1000);
        Assert.Empty(XamlColourScanner.Scan(text, 0, 1000));
        Assert.Null(XamlColourScanner.At(text, 22));
        Assert.Null(XamlGeometryText.At(text, 22));
        Assert.NotEmpty(XamlColourScanner.Scan(line, 0, line.Length));
    }

    [Fact]
    public void TheTokenAtTheCaretIncludesItsEnd()
    {
        const string text = "<Border Background=\"#FF0000\" Width=\"3\"/>";
        int start = text.IndexOf('#');
        Assert.Equal("#FF0000", XamlColourScanner.At(text, start)?.Text);
        Assert.Equal("#FF0000", XamlColourScanner.At(text, start + 7)?.Text);
        Assert.Null(XamlColourScanner.At(text, text.IndexOf('3')));
        Assert.Null(XamlColourScanner.At(text, 2));
    }

    [Fact]
    public void GeometryMarkupIsFoundUnderThePointer()
    {
        const string text = """
            <Grid>
              <Path Data="M 0,0 L 10,10 Z" Fill="Red"/>
              <PathGeometry x:Key="Arrow" Figures="M0,0 L4,4"/>
              <StreamGeometry x:Key="Tick">M 1,5 L 4,8 L 9,2</StreamGeometry>
              <Path Data="{StaticResource Tick}"/>
              <TextBlock Text="M 0,0 L 1,1"/>
            </Grid>
            """;
        string At(string marker) => XamlGeometryText.At(text, text.IndexOf(marker, StringComparison.Ordinal) + 1)?.Text ?? "";
        Assert.Equal("M 0,0 L 10,10 Z", At("M 0,0 L 10"));
        Assert.Equal("M0,0 L4,4", At("M0,0 L4"));
        Assert.Equal("M 1,5 L 4,8 L 9,2", At("M 1,5"));
        Assert.Equal("", At("{StaticResource Tick}"));
        Assert.Equal("", At("M 0,0 L 1,1"));
    }

    [Fact]
    public void DynamicResourceIsPreferredOnlyWhereTheFileUsesItMoreForThatKey()
    {
        const string text = """<Grid Background="{DynamicResource Accent}" Tag="{DynamicResource Other}"><Border Background="{DynamicResource ResourceKey=Accent}" BorderBrush="{StaticResource Accent}" Fill="{StaticResource Other}"/></Grid>""";
        Assert.True(XamlColourScanner.PrefersDynamic(text, "Accent"));
        Assert.False(XamlColourScanner.PrefersDynamic(text, "Other"));
        Assert.False(XamlColourScanner.PrefersDynamic(text, "Unused"));
        Assert.False(XamlColourScanner.PrefersDynamic(text, "Acc"));
    }

    private const string Namespaces = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    private static async Task<WpfIndexSnapshot> IndexAsync(Dictionary<string, string> files)
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio.XamlColourTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var entries = new List<WorkspaceFile>();
            foreach (var (name, text) in files)
            {
                var path = Path.Combine(root, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllTextAsync(path, text);
                entries.Add(new WorkspaceFile(path, name, "Page"));
            }
            var project = Path.Combine(root, "App.csproj");
            return await new WpfIndexService().IndexAsync(new WorkspaceSnapshot(project, "10.0", [new WorkspaceProject("1", "App", project, "net10.0-windows", null, true, entries)], []));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ResourceReferencesAreWrittenAsValidXamlOrNotAtAll()
    {
        Assert.Equal("{StaticResource Accent}", XamlColourScanner.ResourceReferenceText("Accent", "<Grid/>"));
        Assert.Equal("{StaticResource A&amp;B}", XamlColourScanner.ResourceReferenceText("A&B", "<Grid/>"));
        Assert.Equal("{StaticResource A&quot;B&apos;&lt;}", XamlColourScanner.ResourceReferenceText("A\"B'<", "<Grid/>"));
        Assert.Equal("{DynamicResource A&amp;B}", XamlColourScanner.ResourceReferenceText("A&B", "<Grid Background=\"{DynamicResource A&amp;B}\"/>"));
        foreach (var unwritable in new[] { "A}B", "A,B", "A B", "A=B", "{A", "" })
            Assert.Null(XamlColourScanner.ResourceReferenceText(unwritable, "<Grid/>"));
    }

    [Fact]
    public async Task KeysThatCannotBeWrittenInAMarkupExtensionAreNotOffered()
    {
        var index = await IndexAsync(new()
        {
            ["App.xaml"] = $"<Application {Namespaces}><Application.Resources><SolidColorBrush x:Key=\"A&amp;B\" Color=\"Red\"/><SolidColorBrush x:Key=\"C,D\" Color=\"Red\"/></Application.Resources></Application>",
        });
        var (path, text) = FileIn(index, "App.xaml");
        Assert.Equal(["A&B"], XamlColourResources.For(index).KeysWith(Argb(0xFFFF0000), colorTyped: false, path, text, 0));
    }

    private static (string Path, string Text) FileIn(WpfIndexSnapshot index, string name)
    {
        var file = index.Texts.Single(pair => pair.Key.Replace('\\', '/').EndsWith("/" + name, StringComparison.OrdinalIgnoreCase));
        return (file.Key, file.Value);
    }

    [Fact]
    public async Task OnlyResourcesTheValueCanReachAreOffered()
    {
        var index = await IndexAsync(new()
        {
            ["App.xaml"] = $"<Application {Namespaces}><Application.Resources><ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"Themes/Colours.xaml\"/></ResourceDictionary.MergedDictionaries><SolidColorBrush x:Key=\"AppRed\" Color=\"Red\"/></ResourceDictionary></Application.Resources></Application>",
            ["Themes/Colours.xaml"] = $"<ResourceDictionary {Namespaces}><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"../Themes/More.xaml\"/></ResourceDictionary.MergedDictionaries><SolidColorBrush x:Key=\"ThemeRed\" Color=\"Red\"/><Style x:Key=\"S\" TargetType=\"Border\"><Style.Resources><SolidColorBrush x:Key=\"StyleRed\" Color=\"Red\"/></Style.Resources></Style></ResourceDictionary>",
            ["Themes/More.xaml"] = $"<ResourceDictionary {Namespaces}><SolidColorBrush x:Key=\"MoreRed\" Color=\"Red\"/></ResourceDictionary>",
            ["Unmerged.xaml"] = $"<ResourceDictionary {Namespaces}><SolidColorBrush x:Key=\"LooseRed\" Color=\"Red\"/></ResourceDictionary>",
            ["OtherWindow.xaml"] = $"<Window {Namespaces}><Window.Resources><SolidColorBrush x:Key=\"OtherRed\" Color=\"Red\"/></Window.Resources><Grid/></Window>",
            ["View.xaml"] = $"<UserControl {Namespaces}>\n<UserControl.Resources><SolidColorBrush x:Key=\"ViewRed\" Color=\"Red\"/></UserControl.Resources>\n<StackPanel>\n<Grid><Grid.Resources><SolidColorBrush x:Key=\"GridRed\" Color=\"Red\"/></Grid.Resources><Border Background=\"#F00\"/></Grid>\n<StackPanel><StackPanel.Resources><SolidColorBrush x:Key=\"SiblingRed\" Color=\"Red\"/></StackPanel.Resources></StackPanel>\n</StackPanel>\n</UserControl>",
        });
        var resources = XamlColourResources.For(index);
        var (path, text) = FileIn(index, "View.xaml");
        int value = text.IndexOf("#F00", StringComparison.Ordinal);
        Assert.Equal(["AppRed", "GridRed", "MoreRed", "ThemeRed", "ViewRed"], resources.KeysWith(Argb(0xFFFF0000), colorTyped: false, path, text, value).Order(StringComparer.Ordinal));
        // Edited since the index read it: an element's own resources cannot be placed any more, so they are not offered.
        string edited = text.Replace("<StackPanel>\n<Grid>", "<StackPanel>\n\n<Grid>", StringComparison.Ordinal);
        Assert.Equal(["AppRed", "MoreRed", "ThemeRed", "ViewRed"], resources.KeysWith(Argb(0xFFFF0000), colorTyped: false, path, edited, edited.IndexOf("#F00", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ABrushOpacityAppliesToTheColourItReferences()
    {
        var index = await IndexAsync(new()
        {
            ["Theme.xaml"] = $"<ResourceDictionary {Namespaces}><Color x:Key=\"BaseColor\">#FF2D7DD2</Color><SolidColorBrush x:Key=\"Accent\" Color=\"{{StaticResource BaseColor}}\" Opacity=\"0.5\"/></ResourceDictionary>",
        });
        var resources = XamlColourResources.For(index);
        Assert.Equal(Argb(0x802D7DD2), resources.Resolve("Accent")!.Colour);
        var (path, text) = FileIn(index, "Theme.xaml");
        Assert.Empty(resources.KeysWith(Argb(0xFF2D7DD2), colorTyped: false, path, text, 0));
        Assert.Equal(["Accent"], resources.KeysWith(Argb(0x802D7DD2), colorTyped: false, path, text, 0));
    }

    [Fact]
    public async Task ResourcesResolveThroughTheIndexWithEveryThemeListed()
    {
        var index = await IndexAsync(new()
        {
            ["Dark.xaml"] = $"<ResourceDictionary {Namespaces}><Color x:Key=\"BaseColor\">#1E1E1E</Color><SolidColorBrush x:Key=\"WindowBrush\" Color=\"{{StaticResource BaseColor}}\"/><SolidColorBrush x:Key=\"Accent\" Color=\"#2D7DD2\" Opacity=\"0.5\"/></ResourceDictionary>",
            ["Light.xaml"] = $"<ResourceDictionary {Namespaces}><SolidColorBrush x:Key=\"WindowBrush\" Color=\"#FFFFFF\"/><Thickness x:Key=\"Gap\">4</Thickness></ResourceDictionary>",
            ["View.xaml"] = $"<UserControl {Namespaces}><Border Background=\"{{StaticResource WindowBrush}}\" BorderBrush=\"{{DynamicResource Accent}}\" Margin=\"{{StaticResource Gap}}\"/></UserControl>",
        });
        var resources = XamlColourResources.For(index);
        Assert.Same(resources, XamlColourResources.For(index));
        var window = resources.Resolve("WindowBrush")!;
        Assert.Equal(2, window.Definitions.Count);
        var dark = Assert.Single(window.Definitions, definition => definition.FileName == "Dark.xaml");
        Assert.Equal(Argb(0xFF1E1E1E), dark.Colour);
        Assert.Equal("BaseColor", dark.Via);
        var lightFirst = resources.Resolve("WindowBrush", window.Definitions.Single(definition => definition.FileName == "Light.xaml").Path)!;
        Assert.Equal(Argb(0xFFFFFFFF), lightFirst.Colour);
        Assert.Contains("Dark.xaml #1E1E1E", window.Describe(), StringComparison.Ordinal);
        Assert.Contains("Light.xaml #FFFFFF", window.Describe(), StringComparison.Ordinal);
        Assert.Equal(Argb(0x802D7DD2), resources.Resolve("Accent")!.Colour);
        Assert.Null(resources.Resolve("Gap"));
        Assert.True(resources.Resolve("BaseColor")!.Definitions[0].IsColor);
        var (darkPath, darkText) = FileIn(index, "Dark.xaml");
        var (lightPath, lightText) = FileIn(index, "Light.xaml");
        Assert.Equal(["BaseColor"], resources.KeysWith(Argb(0xFF1E1E1E), colorTyped: true, darkPath, darkText, 0));
        Assert.Empty(resources.KeysWith(Argb(0xFF1E1E1E), colorTyped: false, lightPath, lightText, 0));
        Assert.Equal(["WindowBrush"], resources.KeysWith(Argb(0xFFFFFFFF), colorTyped: false, lightPath, lightText, 0));
        var brushes = resources.KeysByColour(colorTyped: false, darkPath, darkText, 0);
        Assert.Equal(["WindowBrush"], brushes[Argb(0xFF1E1E1E)]);
        Assert.Equal(["Accent"], brushes[Argb(0x802D7DD2)]);
        Assert.False(brushes.ContainsKey(Argb(0xFFFFFFFF))); // Light.xaml is not reachable from Dark.xaml.
        var colours = resources.ProjectColours();
        Assert.Contains(colours, use => use.Colour == Argb(0xFF1E1E1E) && use.Keys.Contains("BaseColor") && use.Keys.Contains("WindowBrush"));
        Assert.Equal(colours.OrderByDescending(use => use.Uses).Select(use => use.Uses), colours.Select(use => use.Uses));
    }
}
