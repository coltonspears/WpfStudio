using System.Xml.Linq;
using WpfStudio.Core.Wpf.SvgImport;

namespace WpfStudio.Core.Tests.SvgImport;

public sealed class SvgImportConverterTests
{
    private const string Ns = "xmlns=\"http://www.w3.org/2000/svg\"";

    private static SvgImportConversion Convert(string body, SvgImportOutput output = SvgImportOutput.DrawingImage, string viewBox = "0 0 24 24",
        int decimals = 2, bool foreground = false, bool freeze = false)
    {
        var svg = $"<svg {Ns} viewBox=\"{viewBox}\">{body}</svg>";
        return SvgImportConverter.Convert(svg, new SvgImportSettings(output, "Icon", decimals, foreground, freeze));
    }

    private static string Xaml(string body, SvgImportOutput output = SvgImportOutput.DrawingImage, int decimals = 2, bool foreground = false)
    {
        var result = Convert(body, output, decimals: decimals, foreground: foreground);
        Assert.True(result.Succeeded, result.Error);
        return result.Xaml;
    }

    /// <summary>The generated XAML inside a dictionary that declares the prefixes every XAML file has.</summary>
    internal static XElement Parse(string xaml) =>
        XElement.Parse($"<ResourceDictionary xmlns=\"{SvgImportConverter.PresentationNamespace}\" xmlns:x=\"{SvgImportConverter.XamlNamespace}\">{xaml}</ResourceDictionary>");

    /// <summary>The elements called <paramref name="name"/>, leaving out the transparent frame that sizes every DrawingImage.</summary>
    private static IEnumerable<XElement> All(string xaml, string name) =>
        Parse(xaml).Descendants(XName.Get(name, SvgImportConverter.PresentationNamespace)).Where(element => (string?)element.Attribute("Brush") != "Transparent");

    private static XElement One(string xaml, string name) => Assert.Single(All(xaml, name));

    // ------------------------------------------------------------------ Shapes

    [Fact]
    public void RectangleBecomesAClockwiseNonzeroGeometry()
    {
        var drawing = One(Xaml("<rect x='2' y='3' width='10' height='5' fill='red'/>"), "GeometryDrawing");
        Assert.Equal("#FF0000", (string?)drawing.Attribute("Brush"));
        Assert.Equal("F1 M2,3 L12,3 12,8 2,8 Z", (string?)drawing.Attribute("Geometry"));
    }

    [Fact]
    public void RoundedRectangleTakesTheMissingRadiusFromTheOtherAndClampsIt()
    {
        var geometry = (string?)One(Xaml("<rect width='10' height='4' rx='3'/>"), "GeometryDrawing").Attribute("Geometry");
        Assert.Equal("F1 M3,0 L7,0 A3,2 0 0 1 10,2 L10,2 A3,2 0 0 1 7,4 L3,4 A3,2 0 0 1 0,2 L0,2 A3,2 0 0 1 3,0 Z", geometry);
    }

    [Fact]
    public void CircleAndEllipseAreFourQuarterArcs()
    {
        Assert.Equal("F1 M15,10 A5,5 0 0 1 10,15 5,5 0 0 1 5,10 5,5 0 0 1 10,5 5,5 0 0 1 15,10 Z", (string?)One(Xaml("<circle cx='10' cy='10' r='5'/>"), "GeometryDrawing").Attribute("Geometry"));
        Assert.Equal("F1 M14,10 A4,2 0 0 1 10,12 4,2 0 0 1 6,10 4,2 0 0 1 10,8 4,2 0 0 1 14,10 Z", (string?)One(Xaml("<ellipse cx='10' cy='10' rx='4' ry='2'/>"), "GeometryDrawing").Attribute("Geometry"));
    }

    [Fact]
    public void LineHasNoFillAndNeedsAStroke()
    {
        Assert.Equal("Nothing to draw", Convert("<line x1='0' y1='0' x2='10' y2='10'/>").Summary);
        var drawing = One(Xaml("<line x1='0' y1='0' x2='10' y2='10' stroke='blue'/>"), "GeometryDrawing");
        Assert.Null(drawing.Attribute("Brush"));
        Assert.Equal("#0000FF", (string?)drawing.Descendants().Single(e => e.Name.LocalName == "Pen").Attribute("Brush"));
    }

    [Fact]
    public void PolylineStaysOpenAndPolygonCloses()
    {
        Assert.Equal("F1 M0,0 L10,0 10,10", (string?)One(Xaml("<polyline points='0,0 10,0 10,10'/>"), "GeometryDrawing").Attribute("Geometry"));
        Assert.Equal("F1 M0,0 L10,0 10,10 Z", (string?)One(Xaml("<polygon points='0 0 10 0 10 10'/>"), "GeometryDrawing").Attribute("Geometry"));
    }

    [Fact]
    public void ShapesWithoutSizeDrawNothing()
    {
        var result = Convert("<rect width='0' height='5'/><circle r='0'/><ellipse rx='0' ry='2'/><polygon points='1 1'/><path d=''/>");
        Assert.Equal("Nothing to draw", result.Summary);
        Assert.Empty(All(result.Xaml, "GeometryDrawing"));
    }

    [Fact]
    public void TheDrawingImageKeepsTheViewBoxAsItsSize()
    {
        var group = One(Xaml("<path d='M4 4h2v2z'/>"), "DrawingGroup");
        Assert.Equal("M0,0 L24,0 24,24 0,24 Z", (string?)group.Attribute("ClipGeometry"));
        var frame = group.Elements().First(); // the frame keeps the viewBox's margins in the image's size
        Assert.Equal("Transparent", (string?)frame.Attribute("Brush"));
        Assert.Equal("M0,0 L24,0 24,24 0,24 Z", (string?)frame.Attribute("Geometry"));
    }

    [Fact]
    public void AViewBoxThatDoesNotStartAtZeroIsShifted()
    {
        var result = Convert("<path d='M10 10h5v5z'/>", viewBox: "10 10 20 20");
        var group = Parse(result.Xaml).Descendants().First(e => e.Name.LocalName == "DrawingGroup");
        Assert.Equal("1,0,0,1,-10,-10", (string?)group.Attribute("Transform"));
        Assert.Equal("M10,10 L30,10 30,30 10,30 Z", (string?)group.Attribute("ClipGeometry"));
        var viewbox = Convert("<path d='M10 10h5v5z'/>", SvgImportOutput.Viewbox, viewBox: "10 10 20 20").Xaml;
        Assert.Contains("<Canvas Width=\"20\" Height=\"20\" ClipToBounds=\"True\">", viewbox, StringComparison.Ordinal);
        Assert.Contains("<Canvas RenderTransform=\"1,0,0,1,-10,-10\">", viewbox, StringComparison.Ordinal);
    }

    [Fact]
    public void WidthAndHeightStandInForAMissingViewBoxAndUnitsConvertAt96Dpi()
    {
        var result = SvgImportConverter.Convert($"<svg {Ns} width='1in' height='72pt'><rect width='10mm' height='1cm'/></svg>", new SvgImportSettings(Decimals: 2));
        Assert.Contains("ClipGeometry=\"M0,0 L96,0 96,96 0,96 Z\"", result.Xaml, StringComparison.Ordinal);
        Assert.Contains("Geometry=\"F1 M0,0 L37.8,0 37.8,37.8 0,37.8 Z\"", result.Xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void ARootSizedInPercentFallsBackToBrowserSizeWithOneNote()
    {
        var result = SvgImportConverter.Convert($"<svg {Ns} width='100%' height='100%'><rect width='10' height='10'/></svg>", new SvgImportSettings());
        Assert.Contains("ClipGeometry=\"M0,0 L300,0 300,150 0,150 Z\"", result.Xaml, StringComparison.Ordinal);
        Assert.Equal(["The SVG has no viewBox, width or height, so the picture is 300 by 150, as browsers draw it."], result.Notes);
    }

    [Fact]
    public void PercentagesAreOfTheViewportAndFontUnitsAreRefused()
    {
        var result = Convert("<rect width='50%' height='25%'/><rect width='2em' height='2em'/>", viewBox: "0 0 200 100");
        Assert.Contains("Geometry=\"F1 M0,0 L100,0 100,25 0,25 Z\"", result.Xaml, StringComparison.Ordinal);
        Assert.Contains(result.Notes, note => note.Contains("em depend on a font", StringComparison.Ordinal));
        Assert.Equal("1 rectangle", result.Summary);
    }

    // ------------------------------------------------------------------ The Viewbox form

    [Fact]
    public void ViewboxUsesRectangleEllipseAndLineWhereTheyAreExact()
    {
        var xaml = Xaml("<rect x='2' y='3' width='10' height='5' rx='1' fill='red' stroke='black' stroke-width='2'/>" +
            "<circle cx='12' cy='12' r='4' fill='lime'/><line x1='1' y1='2' x2='3' y2='4' stroke='blue'/><path d='M0 0h1v1z'/>", SvgImportOutput.Viewbox);
        var rectangle = One(xaml, "Rectangle");
        // WPF draws a Rectangle's stroke inside its bounds, so the box grows by half the thickness on each side.
        Assert.Equal(["1", "2", "12", "7", "1", "1"], new[] { "Canvas.Left", "Canvas.Top", "Width", "Height", "RadiusX", "RadiusY" }.Select(name => (string?)rectangle.Attribute(name)));
        Assert.Equal("4", (string?)rectangle.Attribute("StrokeMiterLimit"));
        var ellipse = One(xaml, "Ellipse");
        Assert.Equal(["8", "8", "8", "8", "#00FF00"], new[] { "Canvas.Left", "Canvas.Top", "Width", "Height", "Fill" }.Select(name => (string?)ellipse.Attribute(name)));
        var line = One(xaml, "Line");
        Assert.Equal(["1", "2", "3", "4", "#0000FF", "1"], new[] { "X1", "Y1", "X2", "Y2", "Stroke", "StrokeThickness" }.Select(name => (string?)line.Attribute(name)));
        Assert.Equal("F1 M0,0 L1,0 1,1 Z", (string?)One(xaml, "Path").Attribute("Data"));
        Assert.StartsWith("<Viewbox>\n  <Canvas Width=\"24\" Height=\"24\" ClipToBounds=\"True\">\n    <Rectangle ", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void ViewboxWritesTransformedShapesAsPathsWithARenderTransform()
    {
        var xaml = Xaml("<rect width='4' height='4' transform='translate(5 6)'/><g transform='scale(2)' opacity='0.5'><circle r='1'/></g>", SvgImportOutput.Viewbox);
        Assert.Empty(All(xaml, "Rectangle"));
        Assert.Single(All(xaml, "Ellipse")); // exact inside its transformed group
        var path = All(xaml, "Path").First();
        Assert.Equal("1,0,0,1,5,6", (string?)path.Attribute("RenderTransform"));
        var group = All(xaml, "Canvas").Single(canvas => canvas.Attribute("Opacity") is not null);
        Assert.Equal("0.5", (string?)group.Attribute("Opacity"));
        Assert.Equal("2,0,0,2,0,0", (string?)group.Attribute("RenderTransform"));
    }

    // ------------------------------------------------------------------ Transforms

    [Theory]
    [InlineData("translate(5)", "1,0,0,1,5,0")]
    [InlineData("translate(5, 6)", "1,0,0,1,5,6")]
    [InlineData("scale(2)", "2,0,0,2,0,0")]
    [InlineData("scale(2 3)", "2,0,0,3,0,0")]
    [InlineData("rotate(90)", "0,1,-1,0,0,0")]
    [InlineData("rotate(90 10 10)", "0,1,-1,0,20,0")]
    [InlineData("skewX(45)", "1,0,1,1,0,0")]
    [InlineData("skewY(45)", "1,1,0,1,0,0")]
    [InlineData("matrix(1 2 3 4 5 6)", "1,2,3,4,5,6")]
    [InlineData("translate(10,0) scale(2)", "2,0,0,2,10,0")]
    [InlineData("scale(2) translate(10,0)", "2,0,0,2,20,0")]
    [InlineData("rotate(30deg)", "0.866,0.5,-0.5,0.866,0,0")]
    public void EachTransformBecomesOneMatrix(string transform, string expected)
    {
        var group = Parse(Xaml($"<path d='M0 0h1v1z' transform='{transform}'/>")).Descendants().Last(e => e.Name.LocalName == "DrawingGroup");
        Assert.Equal(expected, (string?)group.Attribute("Transform"));
    }

    [Fact]
    public void GroupTransformsNestAndAnUnreadableOneIsReported()
    {
        var result = Convert("<g transform='translate(1 1)'><g transform='scale(2)'><path d='M0 0h1v1z'/></g></g><path d='M0 0h1v1z' transform='spin(3)'/>");
        var groups = Parse(result.Xaml).Descendants().Where(e => e.Name.LocalName == "DrawingGroup" && e.Attribute("Transform") is not null).ToList();
        Assert.Equal(["1,0,0,1,1,1", "2,0,0,2,0,0"], groups.Select(group => (string?)group.Attribute("Transform")));
        Assert.Contains(result.Notes, note => note.Contains("spin(3)", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ Styles

    [Fact]
    public void StyleAttributeBeatsRuleBeatsPresentationAttribute()
    {
        var css = "<style>.a{fill:green} #b{fill:yellow}</style>";
        Assert.Equal("#0000FF", Brush(css + "<rect class='a' fill='red' style='fill:blue' width='1' height='1'/>"));
        Assert.Equal("#008000", Brush(css + "<rect class='a' fill='red' width='1' height='1'/>"));
        Assert.Equal("#FFFF00", Brush(css + "<rect id='b' class='a' width='1' height='1'/>")); // an id rule beats a class rule
        Assert.Equal("#FF0000", Brush("<rect fill='red' width='1' height='1'/>"));
    }

    private static string? Brush(string body) => (string?)All(Xaml(body), "GeometryDrawing").Last().Attribute("Brush");

    [Fact]
    public void PropertiesInheritThroughGroupsAndUse()
    {
        Assert.Equal("#FF0000", Brush("<g fill='red'><g><rect width='1' height='1'/></g></g>"));
        Assert.Equal("#00FF00", Brush("<g style='fill:lime'><rect width='1' height='1' fill='inherit'/></g>"));
        Assert.Equal("#0000FF", Brush("<defs><rect id='r' width='1' height='1'/></defs><use href='#r' fill='blue'/>"));
    }

    [Fact]
    public void IllustratorClassRulesWithCommaListsElementAndCompoundSelectors()
    {
        var css = "<style><![CDATA[ /* exported */ .cls-1,.cls-2{fill:#123456;} rect{fill:#abcdef} path.cls-3{fill:#ff0} svg path{fill:red} a:hover{fill:red} @media print{.cls-1{fill:#000}} ]]></style>";
        Assert.Equal("#123456", Brush(css + "<path class='cls-2' d='M0 0h1v1z'/>"));
        Assert.Equal("#123456", Brush(css + "<rect class='cls-1' width='1' height='1'/>"));
        Assert.Equal("#ABCDEF", Brush(css + "<rect width='1' height='1'/>"));
        Assert.Equal("#FFFF00", Brush(css + "<path class='x cls-3' d='M0 0h1v1z'/>"));
        Assert.Equal("#000000", Brush(css + "<path d='M0 0h1v1z'/>")); // descendant and pseudo-class rules are left out
    }

    [Fact]
    public void HiddenElementsAreLeftOutButAVisibleChildOfAHiddenGroupShows()
    {
        var result = Convert("<rect display='none' width='1' height='1'/><g style='display:none'><rect width='1' height='1'/></g>" +
            "<g visibility='hidden'><rect width='2' height='2'/><rect visibility='visible' fill='red' width='3' height='3'/></g>");
        Assert.Equal("1 rectangle", result.Summary);
        Assert.Equal("#FF0000", (string?)All(result.Xaml, "GeometryDrawing").Last().Attribute("Brush"));
    }

    [Fact]
    public void OpacityWrapsAndFillOpacityFoldsIntoTheColour()
    {
        Assert.Equal("#80FF0000", Brush("<rect width='1' height='1' fill='red' fill-opacity='0.5'/>"));
        Assert.Equal("#80FF0000", Brush("<rect width='1' height='1' fill='red' style='fill-opacity:50%'/>"));
        var group = Parse(Xaml("<g opacity='0.25'><rect width='1' height='1'/></g>")).Descendants().Last(e => e.Name.LocalName == "DrawingGroup");
        Assert.Equal("0.25", (string?)group.Attribute("Opacity"));
        Assert.Equal("Nothing to draw", Convert("<rect width='1' height='1' opacity='0'/>").Summary);
    }

    // ------------------------------------------------------------------ Colours

    [Theory]
    [InlineData("#f00", "#FF0000")]
    [InlineData("#f008", "#88FF0000")]
    [InlineData("#00ff7f", "#00FF7F")]
    [InlineData("#00ff7f80", "#8000FF7F")]
    [InlineData("rgb(255, 0, 0)", "#FF0000")]
    [InlineData("rgb(100%,50%,0%)", "#FF8000")]
    [InlineData("rgba(0,0,255,0.5)", "#800000FF")]
    [InlineData("rgb(0 0 255 / 50%)", "#800000FF")]
    [InlineData("hsl(120, 100%, 50%)", "#00FF00")]
    [InlineData("hsla(240deg,100%,50%,0.5)", "#800000FF")]
    [InlineData("cornflowerblue", "#6495ED")]
    [InlineData("DarkSlateGrey", "#2F4F4F")]
    [InlineData("transparent", "#00000000")]
    [InlineData("#fff icc-color(x, 1)", "#FFFFFF")]
    public void EveryColourFormIsRead(string color, string expected) => Assert.Equal(expected, Brush($"<rect width='1' height='1' fill='{color}'/>"));

    [Fact]
    public void ColourParserRefusesWhatIsNotAColour()
    {
        Assert.Null(SvgImportColor.Parse("#12"));
        Assert.Null(SvgImportColor.Parse("#ggg"));
        Assert.Null(SvgImportColor.Parse("rgb(1,2)"));
        Assert.Null(SvgImportColor.Parse("notacolour"));
        var result = Convert("<rect width='1' height='1' fill='bogus'/><rect width='1' height='1' fill='none'/>");
        Assert.Contains(result.Notes, note => note.Contains("bogus", StringComparison.Ordinal));
        Assert.Equal("Nothing to draw", result.Summary);
    }

    [Fact]
    public void CurrentColorIsBlackWithANoteUnlessTheColourIsGiven()
    {
        var result = Convert("<rect width='1' height='1' fill='currentColor'/>");
        Assert.Equal("#000000", (string?)All(result.Xaml, "GeometryDrawing").Last().Attribute("Brush"));
        Assert.Contains(result.Notes, note => note.StartsWith("currentColor is drawn black", StringComparison.Ordinal));
        Assert.Equal("#FF0000", Brush("<g color='red'><rect width='1' height='1' fill='currentColor'/></g>"));
    }

    // ------------------------------------------------------------------ Gradients

    private const string Stops = "<stop offset='0' stop-color='red'/><stop offset='100%' style='stop-color:blue;stop-opacity:.5'/>";

    [Fact]
    public void BoundingBoxLinearGradientUsesWpfDefaults()
    {
        var result = Convert($"<defs><linearGradient id='g'>{Stops}</linearGradient></defs><rect width='10' height='10' fill='url(#g)'/>");
        var brush = One(result.Xaml, "LinearGradientBrush");
        Assert.Equal("0,0", (string?)brush.Attribute("StartPoint"));
        Assert.Equal("1,0", (string?)brush.Attribute("EndPoint"));
        Assert.Null(brush.Attribute("MappingMode"));
        Assert.Equal(["#FF0000", "#800000FF"], brush.Elements().Select(stop => (string?)stop.Attribute("Color")));
        Assert.Equal(["0", "1"], brush.Elements().Select(stop => (string?)stop.Attribute("Offset")));
        Assert.Equal("1 rectangle, 1 gradient", result.Summary);
    }

    [Fact]
    public void UserSpaceGradientIsAbsoluteAndItsTransformIsTheBrushTransform()
    {
        var xaml = Xaml($"<linearGradient id='g' gradientUnits='userSpaceOnUse' x1='2' y1='3' x2='50%' y2='20' gradientTransform='rotate(90)' spreadMethod='reflect'>{Stops}</linearGradient>" +
            "<rect width='10' height='10' fill='url(#g)'/>");
        var brush = One(xaml, "LinearGradientBrush");
        Assert.Equal("2,3", (string?)brush.Attribute("StartPoint"));
        Assert.Equal("12,20", (string?)brush.Attribute("EndPoint"));
        Assert.Equal("Absolute", (string?)brush.Attribute("MappingMode"));
        Assert.Equal("Reflect", (string?)brush.Attribute("SpreadMethod"));
        Assert.Equal("0,1,-1,0,0,0", (string?)brush.Attribute("Transform"));
        Assert.Null(brush.Attribute("RelativeTransform"));
    }

    [Fact]
    public void RadialGradientMapsFocusAndRadiusAndBoundingBoxTransformIsRelative()
    {
        var xaml = Xaml($"<radialGradient id='g' cx='0.4' cy='60%' r='.3' fx='.2' gradientTransform='scale(2)' spreadMethod='repeat'>{Stops}</radialGradient>" +
            "<circle r='5' cx='5' cy='5' fill='url(#g)'/>");
        var brush = One(xaml, "RadialGradientBrush");
        Assert.Equal("0.4,0.6", (string?)brush.Attribute("Center"));
        Assert.Equal("0.2,0.6", (string?)brush.Attribute("GradientOrigin"));
        Assert.Equal("0.3", (string?)brush.Attribute("RadiusX"));
        Assert.Equal("0.3", (string?)brush.Attribute("RadiusY"));
        Assert.Equal("Repeat", (string?)brush.Attribute("SpreadMethod"));
        Assert.Equal("2,0,0,2,0,0", (string?)brush.Attribute("RelativeTransform"));
    }

    [Fact]
    public void GradientsInheritStopsAndAttributesThroughHref()
    {
        var xaml = Xaml($"<linearGradient id='base' x2='0' y2='1'>{Stops}</linearGradient>" +
            "<linearGradient id='derived' xlink:href='#base' x2='1' xmlns:xlink='http://www.w3.org/1999/xlink'/>" +
            "<rect width='1' height='1' fill='url(#derived)' stroke='url(\"#base\")'/>");
        var brushes = All(xaml, "LinearGradientBrush").ToList();
        Assert.Equal("1,1", (string?)brushes[0].Attribute("EndPoint")); // x2 its own, y2 from base
        Assert.Equal(2, brushes[0].Elements().Count());
        Assert.Equal("0,1", (string?)brushes[1].Attribute("EndPoint"));
        Assert.NotNull(Parse(xaml).Descendants().SingleOrDefault(e => e.Name.LocalName == "Pen.Brush"));
    }

    [Fact]
    public void AGradientOfOneColourIsASolidBrushAndAMissingOneIsNone()
    {
        Assert.Equal("#00FF00", Brush("<linearGradient id='g'><stop stop-color='lime'/></linearGradient><rect width='1' height='1' fill='url(#g)'/>"));
        var result = Convert("<rect width='1' height='1' fill='url(#nope)'/><rect width='1' height='1' fill='url(#nope) red'/>");
        Assert.Equal("1 rectangle", result.Summary);
        Assert.Contains(result.Notes, note => note.Contains("url(#nope)", StringComparison.Ordinal));
    }

    [Fact]
    public void GradientHrefCyclesEnd()
    {
        var result = Convert("<linearGradient id='a' href='#b'/><linearGradient id='b' href='#a'/><rect width='1' height='1' fill='url(#a)'/>");
        Assert.True(result.Succeeded);
        Assert.Equal("Nothing to draw", result.Summary);
    }

    // ------------------------------------------------------------------ use and defs

    [Fact]
    public void UsePlacesACopyAtXAndYAndDefsDrawNothingThemselves()
    {
        var result = Convert("<defs><path id='p' d='M0 0h2v2z'/></defs><use href='#p' x='5' y='6'/><use xlink:href='#p' xmlns:xlink='http://www.w3.org/1999/xlink'/>");
        Assert.Equal("2 paths", result.Summary);
        var shifted = Parse(result.Xaml).Descendants().Single(e => e.Name.LocalName == "DrawingGroup" && e.Attribute("Transform") is not null);
        Assert.Equal("1,0,0,1,5,6", (string?)shifted.Attribute("Transform"));
    }

    [Fact]
    public void UseOfASymbolDrawsItsContent()
    {
        var result = Convert("<symbol id='s'><circle r='1' cx='1' cy='1'/></symbol><use href='#s'/>");
        Assert.Equal("1 circle", result.Summary);
    }

    [Fact]
    public void UseCyclesAreReportedNotFollowed()
    {
        var result = Convert("<g id='a'><rect width='1' height='1'/><use href='#a'/></g><use id='b' href='#c'/><use id='c' href='#b'/>");
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("1 rectangle", result.Summary);
        Assert.Contains(result.Notes, note => note.Contains("refers back to itself", StringComparison.Ordinal));
    }

    [Fact]
    public void ReferencesOutsideTheFileAreNeverFollowed()
    {
        var result = Convert("<use href='other.svg#icon'/><use href='https://example.com/a.svg#b'/><use href='#missing'/>");
        Assert.Equal("Nothing to draw", result.Summary);
        Assert.Contains(result.Notes, note => note.Contains("points outside the file", StringComparison.Ordinal));
        Assert.Contains(result.Notes, note => note.Contains("#missing", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ Clip paths

    [Fact]
    public void ClipPathBecomesTheGroupsClipGeometryInItsUserSpace()
    {
        var result = Convert("<clipPath id='c'><rect width='5' height='5' transform='translate(1 1)'/><circle r='1'/></clipPath><g clip-path='url(#c)'><rect width='10' height='10'/></g>");
        var group = Parse(result.Xaml).Descendants().Single(e => e.Name.LocalName == "DrawingGroup" && e.Attribute("ClipGeometry") is { } clip && clip.Value.StartsWith("F1", StringComparison.Ordinal));
        Assert.Equal("F1 M1,1 L6,1 6,6 1,6 Z M1,0 A1,1 0 0 1 0,1 1,1 0 0 1 -1,0 1,1 0 0 1 0,-1 1,1 0 0 1 1,0 Z", (string?)group.Attribute("ClipGeometry"));
        Assert.Contains("1 clip path", result.Summary, StringComparison.Ordinal);
        var path = One(Xaml("<clipPath id='c'><rect width='5' height='5'/></clipPath><rect width='10' height='10' clip-path='url(#c)'/>", SvgImportOutput.Viewbox), "Path");
        Assert.Equal("F1 M0,0 L5,0 5,5 0,5 Z", (string?)path.Attribute("Clip"));
    }

    [Fact]
    public void ClipChildrenThatOverlapOrDifferInRuleAreUnitedEachWithItsOwnRule()
    {
        // Two identical even-odd rectangles: filled together they cancel and hide everything; SVG unions them.
        var same = Convert("<clipPath id='c' clip-rule='evenodd'><rect width='5' height='5'/><rect width='5' height='5'/></clipPath><g clip-path='url(#c)'><rect width='10' height='10'/></g>");
        Assert.DoesNotContain(All(same.Xaml, "DrawingGroup"), group => group.Attribute("ClipGeometry") is { } clip && clip.Value.Contains("M0,0 L5,0", StringComparison.Ordinal));
        var union = One(same.Xaml, "CombinedGeometry");
        Assert.Equal("DrawingGroup.ClipGeometry", union.Parent!.Name.LocalName);
        Assert.Equal("Union", (string?)union.Attribute("GeometryCombineMode"));
        Assert.Equal("M0,0 L5,0 5,5 0,5 Z", (string?)union.Attribute("Geometry1"));
        Assert.Equal("M0,0 L5,0 5,5 0,5 Z", (string?)union.Attribute("Geometry2"));

        // Apart, but with different rules: each part keeps its own (the first child's rule used to apply to both).
        var mixed = One(Xaml("<clipPath id='c'><path clip-rule='evenodd' d='M0 0h4v4H0z'/><rect x='6' width='4' height='4'/><rect x='12' width='4' height='4'/></clipPath>" +
            "<rect width='20' height='10' clip-path='url(#c)'/>", SvgImportOutput.Viewbox), "Path");
        var outer = mixed.Element(mixed.Name.Namespace + "Path.Clip")!.Element(mixed.Name.Namespace + "CombinedGeometry")!;
        Assert.Equal("M0,0 L4,0 4,4 0,4 Z", (string?)outer.Attribute("Geometry1"));
        var inner = outer.Element(outer.Name.Namespace + "CombinedGeometry.Geometry2")!.Element(outer.Name.Namespace + "CombinedGeometry")!;
        Assert.Equal("F1 M6,0 L10,0 10,4 6,4 Z", (string?)inner.Attribute("Geometry1"));
        Assert.Equal("F1 M12,0 L16,0 16,4 12,4 Z", (string?)inner.Attribute("Geometry2"));

        // Apart and with one rule, the compact form is exact and stays.
        var apart = One(Xaml("<clipPath id='c' clip-rule='evenodd'><rect width='4' height='4'/><rect x='4' width='4' height='4'/></clipPath><rect width='10' height='10' clip-path='url(#c)'/>", SvgImportOutput.Viewbox), "Path");
        Assert.Equal("M0,0 L4,0 4,4 0,4 Z M4,0 L8,0 8,4 4,4 Z", (string?)apart.Attribute("Clip"));
    }

    [Fact]
    public void BoundingBoxClipsAreLeftOutWithANoteAndEmptyClipsHide()
    {
        var result = Convert("<clipPath id='c' clipPathUnits='objectBoundingBox'><rect width='.5' height='.5'/></clipPath><rect width='10' height='10' clip-path='url(#c)'/>" +
            "<clipPath id='e'><text>x</text></clipPath><rect width='3' height='3' clip-path='url(#e)'/>");
        Assert.Contains(result.Notes, note => note.Contains("objectBoundingBox", StringComparison.Ordinal));
        Assert.Single(All(result.Xaml, "GeometryDrawing"), drawing => (string?)drawing.Attribute("Geometry") == "F1 M0,0 L10,0 10,10 0,10 Z");
        Assert.DoesNotContain(All(result.Xaml, "GeometryDrawing"), drawing => ((string?)drawing.Attribute("Geometry"))!.Contains("L3,0", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ Strokes and fill rules

    [Fact]
    public void DashesAreMultiplesOfTheThicknessAndAnOddListRepeats()
    {
        var pen = One(Xaml("<path d='M0 0h10' fill='none' stroke='red' stroke-width='2' stroke-dasharray='4 2 1' stroke-dashoffset='3' stroke-linecap='round' stroke-linejoin='bevel'/>"), "Pen");
        Assert.Equal("2", (string?)pen.Attribute("Thickness"));
        Assert.Equal("Round", (string?)pen.Attribute("StartLineCap"));
        Assert.Equal("Round", (string?)pen.Attribute("EndLineCap"));
        Assert.Equal("Round", (string?)pen.Attribute("DashCap"));
        Assert.Equal("Bevel", (string?)pen.Attribute("LineJoin"));
        var dash = pen.Descendants().Single(e => e.Name.LocalName == "DashStyle");
        Assert.Equal("2 1 0.5 2 1 0.5", (string?)dash.Attribute("Dashes"));
        Assert.Equal("1.5", (string?)dash.Attribute("Offset"));
    }

    [Fact]
    public void ButtCapsAreFlatAndDashEndsAreFlatToo()
    {
        var pen = One(Xaml("<path d='M0 0h10' fill='none' stroke='red' stroke-dasharray='1,1' stroke-miterlimit='8'/>"), "Pen");
        Assert.Null(pen.Attribute("StartLineCap"));
        Assert.Equal("Flat", (string?)pen.Attribute("DashCap"));
        Assert.Equal("8", (string?)pen.Attribute("MiterLimit"));
        var viewbox = One(Xaml("<path d='M0 0h10' fill='none' stroke='red' stroke-width='4' stroke-dasharray='2' stroke-linecap='square'/>", SvgImportOutput.Viewbox), "Path");
        Assert.Equal("0.5 0.5", (string?)viewbox.Attribute("StrokeDashArray"));
        Assert.Equal("Square", (string?)viewbox.Attribute("StrokeStartLineCap"));
        Assert.Null(viewbox.Attribute("StrokeDashCap"));
        Assert.Null(viewbox.Attribute("Fill"));
    }

    [Fact]
    public void ZeroWidthOrNegativeDashesDrawASolidLineOrNone()
    {
        Assert.Equal("Nothing to draw", Convert("<path d='M0 0h10' fill='none' stroke='red' stroke-width='0'/>").Summary);
        var pen = One(Xaml("<path d='M0 0h10' fill='none' stroke='red' stroke-dasharray='2 -1'/>"), "Pen");
        Assert.Empty(pen.Elements());
    }

    [Fact]
    public void FillRuleNonzeroIsWrittenAndEvenOddIsWpfsDefault()
    {
        Assert.StartsWith("F1 ", (string?)One(Xaml("<path d='M0 0h1v1z'/>"), "GeometryDrawing").Attribute("Geometry"), StringComparison.Ordinal);
        Assert.StartsWith("M0,0", (string?)One(Xaml("<path fill-rule='evenodd' d='M0 0h1v1z'/>"), "GeometryDrawing").Attribute("Geometry"), StringComparison.Ordinal);
        Assert.StartsWith("M0,0", (string?)One(Xaml("<g style='fill-rule:evenodd'><path d='M0 0h1v1z'/></g>"), "GeometryDrawing").Attribute("Geometry"), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ What is skipped

    [Fact]
    public void SkippedElementsAreCountedByName()
    {
        var result = Convert("<path d='M0 0h1v1z'/><path d='M0 0h2v2z'/><text>hi<tspan>!</tspan></text><text>x</text><image href='a.png'/>" +
            "<defs><filter id='f'><feGaussianBlur stdDeviation='2'/></filter><mask id='m'/><pattern id='p'/><marker id='k'/></defs>" +
            "<foreignObject/><animate/><animateTransform/><script>alert(1)</script><title>t</title><desc>d</desc><metadata/>" +
            "<sodipodi:namedview xmlns:sodipodi='http://sodipodi.sourceforge.net/DTD/sodipodi-0.dtd'/><unknownThing/>");
        Assert.Equal("2 paths; skipped: 2 text elements, 1 image, 1 filter, 1 mask, 1 pattern, 1 marker, 1 foreign object, 2 animations, 1 script, 1 <unknownThing> element", result.Summary);
    }

    // ------------------------------------------------------------------ Safety and limits

    [Fact]
    public void ADoctypeWithAnExternalEntityIsNeverResolved()
    {
        var secret = Path.Combine(Path.GetTempPath(), "svg-import-secret-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(secret, "TOP-SECRET-CONTENT");
        try
        {
            var uri = new Uri(secret).AbsoluteUri;
            var svg = $"<?xml version='1.0'?><!DOCTYPE svg [<!ENTITY xxe SYSTEM '{uri}'>]><svg {Ns} viewBox='0 0 1 1'><path id='&xxe;' d='M0 0h1v1z'/></svg>";
            var result = SvgImportConverter.Convert(svg, new SvgImportSettings());
            Assert.False(result.Succeeded);
            Assert.Contains("entity", result.Error, StringComparison.Ordinal);
            Assert.DoesNotContain("TOP-SECRET", result.Error + result.Xaml, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(secret);
        }
    }

    [Fact]
    public void AnExternalDtdIsIgnoredAndTheFileStillReads()
    {
        var svg = "<?xml version='1.0' standalone='no'?>\n<!DOCTYPE svg PUBLIC '-//W3C//DTD SVG 1.1//EN' 'http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd'>\n" +
            $"<svg {Ns} viewBox='0 0 1 1'><path d='M0 0h1v1z'/></svg>";
        var result = SvgImportConverter.Convert(svg, new SvgImportSettings());
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("1 path", result.Summary);
    }

    [Fact]
    public void InputOverFiveMegabytesIsRefused()
    {
        var svg = $"<svg {Ns}>" + new string(' ', SvgImportReader.MaxInputLength) + "</svg>";
        var result = SvgImportConverter.Convert(svg, new SvgImportSettings());
        Assert.Contains("larger than 5 MB", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void NestingOverTheLimitIsRefused()
    {
        var deep = string.Concat(Enumerable.Repeat("<g>", 300)) + "<rect width='1' height='1'/>" + string.Concat(Enumerable.Repeat("</g>", 300));
        Assert.Contains("256 levels", Convert(deep).Error, StringComparison.Ordinal);
        var fine = string.Concat(Enumerable.Repeat("<g>", 200)) + "<rect width='1' height='1'/>" + string.Concat(Enumerable.Repeat("</g>", 200));
        Assert.True(Convert(fine).Succeeded);
    }

    [Fact]
    public void MoreThanTheSegmentLimitIsRefusedIncludingWhatUseRepeats()
    {
        var huge = "<path d='M0 0" + string.Concat(Enumerable.Repeat(" l1 1", SvgImportReader.MaxSegments + 1)) + "'/>";
        Assert.Contains("200,000 path segments", Convert(huge).Error, StringComparison.Ordinal);
        // Each level repeats the one below ten times: 10^7 rectangles from a few hundred bytes.
        var bomb = "<defs><rect id='l0' width='1' height='1'/>" + string.Concat(Enumerable.Range(1, 7).Select(level =>
            $"<g id='l{level}'>" + string.Concat(Enumerable.Repeat($"<use href='#l{level - 1}'/>", 10)) + "</g>")) + "</defs><use href='#l7'/>";
        Assert.Contains("path segments", Convert(bomb).Error, StringComparison.Ordinal);
    }

    [Fact]
    public void NotSvgOrNotXmlIsAClearError()
    {
        Assert.Contains("not SVG", SvgImportConverter.Convert("<html/>", new SvgImportSettings()).Error, StringComparison.Ordinal);
        Assert.Contains("not well-formed", SvgImportConverter.Convert("<svg><rect></svg>", new SvgImportSettings()).Error, StringComparison.Ordinal);
        Assert.False(SvgImportConverter.Convert("", new SvgImportSettings()).Succeeded);
    }

    [Fact]
    public void CancellationStopsTheConversion()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => SvgImportConverter.Convert($"<svg {Ns}><rect width='1' height='1'/></svg>", new SvgImportSettings(), cancelled.Token));
    }

    [Fact]
    public void UnreadablePathDataKeepsWhatCameBeforeWithANote()
    {
        var result = Convert("<path id='broken' d='M0 0 L5 5 L9'/>");
        Assert.Equal("F1 M0,0 L5,5", (string?)One(result.Xaml, "GeometryDrawing").Attribute("Geometry"));
        Assert.Contains(result.Notes, note => note.Contains("id=\"broken\"", StringComparison.Ordinal));
    }
}
