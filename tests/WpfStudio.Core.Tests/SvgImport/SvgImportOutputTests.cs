using System.Xml.Linq;
using WpfStudio.Core.Wpf.SvgImport;

namespace WpfStudio.Core.Tests.SvgImport;

public sealed class SvgImportOutputTests
{
    /// <summary>Pictures that exercise every part of the writers; the Shell tests load the same kind through WPF.</summary>
    public static readonly string[] SampleSvgs =
    [
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24'><path d='M12 2L2 22h20z'/></svg>",
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='-4 -4 32 32'><style>.a{fill:#336699}</style><g class='a' transform='rotate(15 12 12)' opacity='.8'>" +
            "<rect x='2' y='2' width='20' height='10' rx='2'/><circle cx='12' cy='18' r='4' stroke='#000' stroke-width='1.5' stroke-dasharray='2 1'/></g></svg>",
        "<svg xmlns='http://www.w3.org/2000/svg' xmlns:xlink='http://www.w3.org/1999/xlink' width='100' height='50'>" +
            "<defs><linearGradient id='g' gradientTransform='rotate(45)'><stop offset='0' stop-color='gold'/><stop offset='1' stop-color='rgba(0,0,0,.5)'/></linearGradient>" +
            "<radialGradient id='r' gradientUnits='userSpaceOnUse' cx='50' cy='25' r='20' fx='40'><stop stop-color='white'/><stop offset='1' stop-color='navy'/></radialGradient>" +
            "<clipPath id='c'><ellipse cx='50' cy='25' rx='45' ry='20'/></clipPath><path id='p' d='M0 0q10 10 20 0t20 0'/></defs>" +
            "<g clip-path='url(#c)'><rect width='100' height='50' fill='url(#g)'/><circle cx='50' cy='25' r='20' fill='url(#r)'/></g>" +
            "<use xlink:href='#p' x='10' y='30' fill='none' stroke='url(#g)' stroke-linecap='round' stroke-linejoin='round'/>" +
            "<line x1='0' y1='49' x2='100' y2='49' stroke='red'/><polyline points='0,0 50,10 100,0' fill='none' stroke='blue' transform='skewX(10)'/></svg>",
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 16 16'><path fill-rule='evenodd' d='M8 0a8 8 0 100 16A8 8 0 008 0zm0 3a5 5 0 110 10A5 5 0 018 3z'/></svg>",
    ];

    public static TheoryData<string> Samples => [.. SampleSvgs];

    private static string Write(string svg, SvgImportOutput output, int decimals = 2, bool foreground = false, bool freeze = false, string key = "Icon")
    {
        var result = SvgImportConverter.Convert(svg, new SvgImportSettings(output, key, decimals, foreground, freeze));
        Assert.True(result.Succeeded, result.Error);
        return result.Xaml;
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void EveryFormIsWellFormedXamlAndDeterministic(string svg)
    {
        foreach (var output in new[] { SvgImportOutput.DrawingImage, SvgImportOutput.Viewbox })
        {
            var xaml = Write(svg, output);
            Assert.Equal(xaml, Write(svg, output));
            var root = Assert.Single(SvgImportConverterTests.Parse(xaml).Elements());
            Assert.Equal(output == SvgImportOutput.Viewbox ? "Viewbox" : "DrawingImage", root.Name.LocalName);
            Assert.DoesNotContain("=\"\"", xaml, StringComparison.Ordinal);
            Assert.DoesNotContain('\r', xaml);
            // Two spaces per level.
            Assert.All(xaml.Split('\n'), line => Assert.Equal(0, (line.Length - line.TrimStart(' ').Length) % 2));
        }
    }

    [Fact]
    public void AllSamplesTogetherCoverEveryWriterBranch()
    {
        var xaml = string.Concat(SampleSvgs.Select(svg => Write(svg, SvgImportOutput.DrawingImage) + Write(svg, SvgImportOutput.Viewbox)));
        foreach (var expected in new[] { "LinearGradientBrush", "RadialGradientBrush", "ClipGeometry=\"F1", "Clip=\"F1", "DashStyle", "StrokeDashArray", "RenderTransform", "Opacity=", "<Line ", "<Ellipse ", "<Rectangle " })
            Assert.Contains(expected, xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void FreezeAddsItsNamespaceAndMarksItIgnorable()
    {
        var xaml = Write(SampleSvgs[0], SvgImportOutput.DrawingImage, freeze: true);
        var image = Assert.Single(SvgImportConverterTests.Parse(xaml).Elements());
        Assert.Equal("True", (string?)image.Attribute(XName.Get("Freeze", "http://schemas.microsoft.com/winfx/2006/xaml/presentation/options")));
        Assert.Equal("PresentationOptions", (string?)image.Attribute(XName.Get("Ignorable", "http://schemas.openxmlformats.org/markup-compatibility/2006")));
        Assert.Equal("Icon", (string?)image.Attribute(XName.Get("Key", SvgImportConverter.XamlNamespace)));
        Assert.DoesNotContain("Freeze", Write(SampleSvgs[0], SvgImportOutput.DrawingImage), StringComparison.Ordinal);
    }

    [Fact]
    public void PathDataCombinesEveryShapeWithItsTransformsApplied()
    {
        const string svg = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='10 10 20 20'><g fill='#222'><rect x='10' y='10' width='2' height='2'/>" +
            "<path d='M0 0h1v1z' transform='translate(20 20) scale(2)'/><circle cx='15' cy='15' r='1' transform='rotate(90 15 15)'/></g></svg>";
        var xaml = Write(svg, SvgImportOutput.PathData, key: "Logo");
        Assert.Equal("<Geometry x:Key=\"Logo\">F1 M0,0 L2,0 2,2 0,2 Z M10,10 L12,10 12,12 Z M5,6 A1,1 90 0 1 4,5 1,1 90 0 1 5,4 1,1 90 0 1 6,5 1,1 90 0 1 5,6 Z</Geometry>", xaml);
    }

    [Fact]
    public void PathDataStaysForShapesThatOnlyTouchOrAreOneElement()
    {
        const string svg = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 4 2'><rect width='2' height='2' fill-rule='evenodd'/>" +
            "<path fill-rule='evenodd' d='M2 0h2v2h-2z M2.5 .5h1v1h-1z'/></svg>";
        Assert.Equal("<Geometry x:Key=\"Icon\">M0,0 L2,0 2,2 0,2 Z M2,0 L4,0 4,2 2,2 Z M2.5,0.5 L3.5,0.5 3.5,1.5 2.5,1.5 Z</Geometry>", Write(svg, SvgImportOutput.PathData));
    }

    [Theory]
    [InlineData("<rect width='1' height='1' stroke='red'/>", "it has strokes")]
    [InlineData("<rect width='1' height='1' fill='red'/><rect width='1' height='1' fill='blue'/>", "it has 2 fill colours")]
    [InlineData("<linearGradient id='g'><stop stop-color='red'/><stop offset='1' stop-color='blue'/></linearGradient><rect width='1' height='1' fill='url(#g)'/>", "it has gradients")]
    [InlineData("<rect width='1' height='1' opacity='.5'/>", "parts of it are clipped or partly transparent")]
    [InlineData("<rect width='1' height='1'/><path fill-rule='evenodd' d='M0 0h1v1z'/>", "its parts use different fill rules")]
    [InlineData("<rect width='1' height='1' fill-rule='evenodd'/><rect width='1' height='1' fill-rule='evenodd'/>", "two of its shapes may overlap")]
    [InlineData("<rect width='1' height='1'/><rect width='1' height='1' transform='matrix(-1 0 0 1 1 0)'/>", "two of its shapes may overlap")]
    [InlineData("<path d='M0 0h1v1z'/><circle cx='.5' cy='.5' r='.3'/>", "two of its shapes may overlap")]
    [InlineData("", "the picture draws nothing")]
    public void PathDataIsOfferedOnlyForOneFillAndNoStroke(string body, string reason)
    {
        var result = SvgImportConverter.Convert($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1 1'>{body}</svg>", new SvgImportSettings(SvgImportOutput.PathData));
        Assert.Equal(reason, result.PathDataUnavailableReason);
        Assert.False(result.Succeeded);
        Assert.Contains(reason, result.Error, StringComparison.Ordinal);
        Assert.Equal("", result.Xaml);
    }

    [Fact]
    public void ForegroundReplacesTheSingleColourInTheViewbox()
    {
        const string svg = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24'><path d='M0 0h4v4z' fill='#123'/><circle cx='12' cy='12' r='3' fill='none' stroke='#112233'/></svg>";
        var result = SvgImportConverter.Convert(svg, new SvgImportSettings(SvgImportOutput.Viewbox, UseForeground: true));
        Assert.Null(result.ForegroundUnavailableReason);
        Assert.Contains("Fill=\"" + SvgImportXamlWriter.ForegroundBinding + "\"", result.Xaml, StringComparison.Ordinal);
        Assert.Contains("Stroke=\"" + SvgImportXamlWriter.ForegroundBinding + "\"", result.Xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("#112233", result.Xaml, StringComparison.Ordinal);
        SvgImportConverterTests.Parse(result.Xaml);
        var plain = SvgImportConverter.Convert(svg, new SvgImportSettings(SvgImportOutput.Viewbox));
        Assert.Contains("#112233", plain.Xaml, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<rect width='1' height='1' fill='red'/><rect width='1' height='1' fill='none' stroke='blue'/>", "it has 2 colours")]
    [InlineData("<rect width='1' height='1' fill='red' fill-opacity='.5'/>", "its colour is partly transparent")]
    [InlineData("<linearGradient id='g'><stop stop-color='red'/><stop offset='1' stop-color='blue'/></linearGradient><rect width='1' height='1' fill='url(#g)'/>", "it has gradients")]
    public void ForegroundNeedsASingleOpaqueColour(string body, string reason)
    {
        var result = SvgImportConverter.Convert($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1 1'>{body}</svg>", new SvgImportSettings(SvgImportOutput.Viewbox, UseForeground: true));
        Assert.Equal(reason, result.ForegroundUnavailableReason);
        Assert.DoesNotContain("{Binding", result.Xaml, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "F1 M0,0 L1,0 1,1 Z")]
    [InlineData(2, "F1 M0.12,0.12 L1.12,0.12 1.12,1.12 Z")]
    [InlineData(4, "F1 M0.1235,0.1235 L1.1235,0.1235 1.1235,1.1235 Z")]
    public void DecimalsApplyToCoordinates(int decimals, string geometry)
    {
        var xaml = Write("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 2 2'><path d='M.12346 .12346h1v1z'/></svg>", SvgImportOutput.DrawingImage, decimals);
        Assert.Contains($"Geometry=\"{geometry}\"", xaml, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Icon", null)]
    [InlineData("_private.Icon-2", null)]
    [InlineData("", "Type a resource key.")]
    [InlineData("2Fast", "A resource key starts with a letter or an underscore.")]
    [InlineData("My Icon", "A resource key cannot hold spaces.")]
    [InlineData("{x:Null}", "A resource key starts with a letter or an underscore.")]
    [InlineData("a\"b", "A resource key cannot hold '\"': use letters, digits, '_', '.' or '-'.")]
    public void ResourceKeysAreChecked(string key, string? problem)
    {
        Assert.Equal(problem, SvgImportConverter.ResourceKeyProblem(key));
        var result = SvgImportConverter.Convert("<svg xmlns='http://www.w3.org/2000/svg'><rect width='1' height='1'/></svg>", new SvgImportSettings(ResourceKey: key));
        Assert.Equal(problem, result.Error);
        // The Viewbox form has no key, so a bad one does not stop it.
        Assert.True(SvgImportConverter.Convert("<svg xmlns='http://www.w3.org/2000/svg'><rect width='1' height='1'/></svg>", new SvgImportSettings(SvgImportOutput.Viewbox, key)).Succeeded);
    }

    [Theory]
    [InlineData("arrow-left 2.svg", "ArrowLeft2")]
    [InlineData("logo.svg", "Logo")]
    [InlineData("24px_home.svg", "Icon24pxHome")]
    [InlineData("---.svg", "Icon")]
    [InlineData(null, "Icon")]
    public void ResourceKeysComeFromFileNames(string? fileName, string expected)
    {
        Assert.Equal(expected, SvgImportConverter.ResourceKeyFromFileName(fileName));
        Assert.Null(SvgImportConverter.ResourceKeyProblem(expected));
    }

    [Theory]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg'/>", true)]
    [InlineData("\uFEFF  \n<svg>", true)]
    [InlineData("<?xml version='1.0'?>\n<!-- Generator: Illustrator -->\n<!DOCTYPE svg PUBLIC '-//W3C//DTD SVG 1.1//EN' 'x.dtd' [<!ENTITY a 'b'>]>\n<svg version='1.1'>", true)]
    [InlineData("<?xml version='1.0'?><html/>", false)]
    [InlineData("<svgfoo/>", false)]
    [InlineData("hello <svg>", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ClipboardTextIsRecognisedAsSvgByItsStart(string? text, bool expected) => Assert.Equal(expected, SvgImportConverter.LooksLikeSvg(text));

    [Fact]
    public void InsertedXamlFollowsTheCaretLinesIndentationAndLineEnds()
    {
        const string document = "<Window>\r\n    <Grid>\r\n        |\r\n";
        var caret = document.IndexOf('|', StringComparison.Ordinal);
        Assert.Equal("        ", SvgImportConverter.LineIndentation(document, caret));
        Assert.Equal("", SvgImportConverter.LineIndentation(document, 0));
        Assert.Equal("<A>\r\n        <B />\r\n\r\n        </A>", SvgImportConverter.Indent("<A>\n<B />\n\n</A>", "        ", "\r\n"));
    }

    [Fact]
    public void ResourceDictionaryFileHoldsTheResourceIndented()
    {
        var xaml = Write(SampleSvgs[0], SvgImportOutput.DrawingImage);
        var file = SvgImportConverter.ResourceDictionary(xaml, "\n");
        var dictionary = XElement.Parse(file);
        Assert.Equal("ResourceDictionary", dictionary.Name.LocalName);
        Assert.Equal("DrawingImage", Assert.Single(dictionary.Elements()).Name.LocalName);
        Assert.Contains("\n  <DrawingImage x:Key=\"Icon\">\n    <DrawingImage.Drawing>", file, StringComparison.Ordinal);
        Assert.EndsWith("</ResourceDictionary>\n", file, StringComparison.Ordinal);
    }

    [Fact]
    public void AReadPictureCanBeWrittenInEveryFormWithoutReadingAgain()
    {
        var picture = SvgImportReader.Read(SampleSvgs[0]);
        Assert.Contains("<DrawingImage", SvgImportConverter.Write(picture, new SvgImportSettings()).Xaml, StringComparison.Ordinal);
        Assert.StartsWith("<Viewbox>", SvgImportConverter.Write(picture, new SvgImportSettings(SvgImportOutput.Viewbox)).Xaml, StringComparison.Ordinal);
        Assert.StartsWith("<Geometry", SvgImportConverter.Write(picture, new SvgImportSettings(SvgImportOutput.PathData)).Xaml, StringComparison.Ordinal);
        Assert.Equal("1 path", picture.Report.Summary);
    }
}
