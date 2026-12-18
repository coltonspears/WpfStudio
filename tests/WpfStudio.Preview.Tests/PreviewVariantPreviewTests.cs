using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using WpfStudio.Contracts;
using WpfStudio.PreviewHost;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Preview.Tests;

/// <summary>WPF › Preview variants… in the preview engine itself: culture, flow direction, theme and scale for one render each.</summary>
[Collection("WPF preview")]
public sealed class PreviewVariantEngineTests(PreviewFixture fixture)
{
    private const string Namespace = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";
    private PreviewEngine Engine => fixture.Engine;

    private static PreviewRequest Request(string text, long version, PreviewVariantSettings? variant) =>
        new("C:/preview/View.xaml", text, version, 400, 300, Variant: variant);

    private static string Messages(PreviewSnapshot snapshot) => string.Join("\n", snapshot.Diagnostics.Select(diagnostic => diagnostic.Message));

    private async Task<string?> ValueAsync(PreviewSnapshot snapshot, string name, string property)
    {
        var node = Assert.Single(snapshot.Nodes, candidate => candidate.Name == name);
        return (await Engine.InspectAsync(new(snapshot.Version, node.Id), default)).Properties.FirstOrDefault(value => value.Name == property)?.Value;
    }

    [Fact]
    public async Task ArabicLaysTheViewOutRightToLeftForThatRenderOnly()
    {
        string text = $"<Grid {Namespace}><Button x:Name='Subject' Width='100' Height='30' HorizontalAlignment='Left' VerticalAlignment='Top' Content='OK' /></Grid>";
        string before = fixture.OnDispatcher(() => CultureInfo.CurrentCulture.Name + "|" + CultureInfo.CurrentUICulture.Name);

        var arabic = await Engine.RenderAsync(Request(text, 7101, new("ar-SA")), default);
        Assert.True(arabic.Success, Messages(arabic));
        // A button on the left of a right-to-left grid is drawn at its right edge.
        Assert.InRange(Assert.Single(arabic.Nodes, node => node.Name == "Subject").Bounds!.X, 299, 301);

        var leftToRight = await Engine.RenderAsync(Request(text, 7102, new("ar-SA", PreviewVariantFlow.LeftToRight)), default);
        Assert.InRange(Assert.Single(leftToRight.Nodes, node => node.Name == "Subject").Bounds!.X, -1, 1);

        var plain = await Engine.RenderAsync(Request(text, 7103, null), default);
        Assert.InRange(Assert.Single(plain.Nodes, node => node.Name == "Subject").Bounds!.X, -1, 1);
        Assert.Equal(before, fixture.OnDispatcher(() => CultureInfo.CurrentCulture.Name + "|" + CultureInfo.CurrentUICulture.Name));
    }

    [Fact]
    public async Task ABoundNumberIsFormattedInTheVariantsCulture()
    {
        string text = $"<Grid {Namespace} xmlns:sys='clr-namespace:System;assembly=mscorlib'><TextBlock x:Name='Subject' Text='{{Binding Source={{x:Static sys:Math.PI}}, StringFormat=N2}}' /></Grid>";

        var german = await Engine.RenderAsync(Request(text, 7201, new("de-DE")), default);
        Assert.True(german.Success, Messages(german));
        Assert.Equal("3,14", await ValueAsync(german, "Subject", "Text"));

        var english = await Engine.RenderAsync(Request(text, 7202, new("en-US")), default);
        Assert.Equal("3.14", await ValueAsync(english, "Subject", "Text"));
    }

    [Fact]
    public async Task TwiceTheScaleGivesTwiceThePixelsAndTheSameLayout()
    {
        string text = $"<Grid {Namespace}><Button x:Name='Subject' Width='100' Height='30' Content='OK' /></Grid>";

        var doubled = await Engine.RenderAsync(Request(text, 7301, new(Scale: 2)), default);
        Assert.True(doubled.Success, Messages(doubled));
        Assert.Equal((800, 600), (doubled.PixelWidth, doubled.PixelHeight));
        Assert.Equal((800, 600), (BinaryPrimitives.ReadInt32BigEndian(doubled.PngBytes!.AsSpan(16, 4)), BinaryPrimitives.ReadInt32BigEndian(doubled.PngBytes!.AsSpan(20, 4))));
        Assert.Equal(100, Assert.Single(doubled.Nodes, node => node.Name == "Subject").Bounds!.Width);

        var plain = await Engine.RenderAsync(Request(text, 7302, null), default);
        Assert.Equal((400, 300), (plain.PixelWidth, plain.PixelHeight));
        Assert.Equal(400, BinaryPrimitives.ReadInt32BigEndian(plain.PngBytes!.AsSpan(16, 4)));
    }

    [Fact]
    public async Task AThemeDictionaryChangesABrushForThatRenderOnly()
    {
        string text = $"<Grid {Namespace}><Border x:Name='Subject' Width='50' Height='50' Background='{{DynamicResource Accent}}' /></Grid>";
        string theme = $"<ResourceDictionary {Namespace}><SolidColorBrush x:Key='Accent' Color='#FF800000' /></ResourceDictionary>";

        var themed = await Engine.RenderAsync(Request(text, 7401, new(ThemePath: "C:/preview/Themes/Dark.xaml", ThemeText: theme)), default);
        Assert.True(themed.Success, Messages(themed));
        Assert.Equal("#FF800000", await ValueAsync(themed, "Subject", "Background"));

        var plain = await Engine.RenderAsync(Request(text, 7402, null), default);
        Assert.True(plain.Success, Messages(plain));
        Assert.NotEqual("#FF800000", await ValueAsync(plain, "Subject", "Background"));
    }

    [Fact]
    public async Task HighContrastSetsTheSystemColoursAndABrokenThemeSaysWhy()
    {
        string text = $"<Grid {Namespace}><Border x:Name='Subject' Width='50' Height='50' Background='{{DynamicResource {{x:Static SystemColors.WindowBrushKey}}}}' /></Grid>";

        var contrast = await Engine.RenderAsync(Request(text, 7501, new(HighContrast: true)), default);
        Assert.True(contrast.Success, Messages(contrast));
        Assert.Equal("#FF000000", await ValueAsync(contrast, "Subject", "Background"));

        var broken = await Engine.RenderAsync(Request(text, 7502, new(ThemePath: "C:/preview/Themes/Broken.xaml", ThemeText: $"<Grid {Namespace} />")), default);
        Assert.False(broken.Success);
        Assert.Contains("Broken.xaml could not be used as the theme", Messages(broken) + broken.Status, StringComparison.Ordinal);

        var unknown = await Engine.RenderAsync(Request(text, 7503, new("xx-Nowhere")), default);
        Assert.False(unknown.Success);
        Assert.Contains("Choose another culture", Messages(unknown) + unknown.Status, StringComparison.Ordinal);
    }
}

/// <summary>Variants through the preview process the shell uses, with the built fixture application's resources and translations.</summary>
public sealed class PreviewVariantProcessTests
{
    private static string FixtureDirectory => Path.Combine(AppContext.BaseDirectory, "CompiledFixture");

    private static PreviewRequest Request(string source) => new("C:/preview/View.xaml", source, 1, 400, 300,
        Path.Combine(FixtureDirectory, "WpfStudio.PreviewFixture.dll"), FixtureDirectory);

    private static async Task<string?> ValueAsync(PreviewClient client, PreviewSnapshot snapshot, string property)
    {
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Diagnostics.Select(diagnostic => diagnostic.Message)));
        var subject = Assert.Single(snapshot.Nodes, node => node.Name == "Subject");
        return (await client.InspectAsync(new(snapshot.Version, subject.Id))).Properties.FirstOrDefault(value => value.Name == property)?.Value;
    }

    [Fact]
    public async Task GermanShowsTheProjectsGermanResourceInTheSameProcess()
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        var request = Request("<TextBlock xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:local='clr-namespace:WpfStudio.PreviewFixture' Name='Subject' Text='{x:Static local:VariantStrings.Greeting}' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' />");
        int? process = null;
        foreach (var (version, culture, expected) in new[] { (1L, "de-DE", "Guten Morgen"), (2L, "en-US", "Good morning"), (3L, "de-DE", "Guten Morgen") })
        {
            var snapshot = await client.RenderAsync(request with { Version = version, Variant = new(culture) });
            Assert.Equal(expected, await ValueAsync(client, snapshot, "Text"));
            // A variant is an ordinary source render: the preview process is not restarted for it.
            process ??= client.ProcessId;
            Assert.Equal(process, client.ProcessId);
        }
    }

    [Fact]
    public async Task AThemeWinsOverTheApplicationsResourceForThatRenderOnly()
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        var request = Request("<TextBlock xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Name='Subject' Text='Themed' Foreground='{StaticResource AppAccent}' />");
        const string theme = "<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'><SolidColorBrush x:Key='AppAccent' Color='#FF800000' /></ResourceDictionary>";

        var themed = await client.RenderAsync(request with { Version = 1, Variant = new(ThemePath: Path.Combine(FixtureDirectory, "Theme", "Dark.xaml"), ThemeText: theme) });
        Assert.Equal("#FF800000", await ValueAsync(client, themed, "Foreground"));

        var plain = await client.RenderAsync(request with { Version = 2 });
        Assert.Equal("#FF008080", await ValueAsync(client, plain, "Foreground"));
    }
}
