using WpfStudio.Core.Wpf.SvgImport;

namespace WpfStudio.Core.Tests.SvgImport;

public sealed class SvgImportPathDataTests
{
    private static string Markup(string data, int decimals = 3)
    {
        var segments = SvgImportPathData.Parse(data, out var error);
        Assert.Null(error);
        return SvgImportPathData.Write(segments, decimals, evenOdd: true);
    }

    [Theory]
    [InlineData("M10 10 L20 20", "M10,10 L20,20")]
    [InlineData("m10 10 l5 5", "M10,10 L15,15")]
    [InlineData("M10 10 H30 V40", "M10,10 L30,10 30,40")]
    [InlineData("M10 10 h20 v30", "M10,10 L30,10 30,40")]
    [InlineData("M0 0 C1 2 3 4 5 6", "M0,0 C1,2 3,4 5,6")]
    [InlineData("M10 10 c1 2 3 4 5 6", "M10,10 C11,12 13,14 15,16")]
    [InlineData("M0 0 Q5 10 10 0", "M0,0 Q5,10 10,0")]
    [InlineData("M10 10 q5 10 10 0", "M10,10 Q15,20 20,10")]
    [InlineData("M0 0 A5 5 0 0 1 10 0", "M0,0 A5,5 0 0 1 10,0")]
    [InlineData("M10 10 a5 5 0 1 0 10 0", "M10,10 A5,5 0 1 0 20,10")]
    [InlineData("M0 0 L10 0 Z", "M0,0 L10,0 Z")]
    [InlineData("M0 0 L10 0 z", "M0,0 L10,0 Z")]
    public void EveryCommandIsWrittenAbsolute(string data, string expected) => Assert.Equal(expected, Markup(data));

    [Fact]
    public void SmoothCubicReflectsThePreviousControlPoint()
    {
        Assert.Equal("M0,0 C0,10 10,10 10,0 10,-10 20,-10 20,0", Markup("M0 0 C0 10 10 10 10 0 S20 -10 20 0"));
        Assert.Equal("M0,0 C0,10 10,10 10,0 10,-10 20,-10 20,0", Markup("M0 0 c0 10 10 10 10 0 s10 -10 10 0"));
        // Without a cubic before it, the first control point is the current point.
        Assert.Equal("M0,0 L5,5 C5,5 10,0 15,5", Markup("M0 0 L5 5 S10 0 15 5"));
    }

    [Fact]
    public void SmoothQuadraticReflectsThePreviousControlPoint()
    {
        Assert.Equal("M0,0 Q5,10 10,0 15,-10 20,0", Markup("M0 0 Q5 10 10 0 T20 0"));
        Assert.Equal("M0,0 Q5,10 10,0 15,-10 20,0", Markup("M0 0 q5 10 10 0 t10 0"));
        Assert.Equal("M0,0 Q0,0 10,0", Markup("M0 0 T10 0"));
    }

    [Fact]
    public void CloseReturnsToTheStartOfTheSubpath() => Assert.Equal("M5,5 L15,5 Z L5,15", Markup("M5 5 l10 0 z l0 10"));

    [Theory]
    [InlineData("M0 0 10 0 10 10", "M0,0 L10,0 10,10")]
    [InlineData("m1 1 2 2 3 3", "M1,1 L3,3 6,6")]
    [InlineData("M0 0 L1 1 2 2", "M0,0 L1,1 2,2")]
    [InlineData("M0 0 C1 1 2 2 3 3 4 4 5 5 6 6", "M0,0 C1,1 2,2 3,3 4,4 5,5 6,6")]
    [InlineData("M0,0 M5,5", "M0,0 M5,5")]
    public void ImplicitRepeatsUseThePreviousCommand(string data, string expected) => Assert.Equal(expected, Markup(data));

    [Theory]
    [InlineData("M1.5.5L-.5-1e-3", "M1.5,0.5 L-0.5,-0.001")]
    [InlineData("M1e2 1E+2", "M100,100")]
    [InlineData("M+1-2", "M1,-2")]
    [InlineData("M0,0L.5.5.5.5", "M0,0 L0.5,0.5 0.5,0.5")]
    [InlineData("M 1 , 2 \n L \t 3,4", "M1,2 L3,4")]
    public void CompactNumbersAreRead(string data, string expected) => Assert.Equal(expected, Markup(data));

    [Theory]
    [InlineData("M0 0a1 1 0 011 1", "M0,0 A1,1 0 0 1 1,1")]
    [InlineData("M0 0a1 1 0 101 1", "M0,0 A1,1 0 1 0 1,1")]
    [InlineData("M0 0A1,1,0,1,1,1,1", "M0,0 A1,1 0 1 1 1,1")]
    [InlineData("M0 0a1 1 0 1 1 1 1 1 1 0 0 1 2 0", "M0,0 A1,1 0 1 1 1,1 1,1 0 0 1 3,1")]
    public void ArcFlagsNeedNoSeparators(string data, string expected) => Assert.Equal(expected, Markup(data));

    [Fact]
    public void ArcsFollowTheSvgSpecialCases()
    {
        Assert.Equal("M0,0 L10,0", Markup("M0 0 A0 5 0 0 1 10 0")); // a zero radius is a line
        Assert.Equal("M0,0", Markup("M0 0 A5 5 0 0 1 0 0")); // an arc to its own start draws nothing
        Assert.Equal("M0,0 A5,5 0 0 1 10,0", Markup("M0 0 A1 1 0 0 1 10 0")); // radii too small to reach grow
        Assert.Equal("M0,0 A5,5 0 0 1 10,0", Markup("M0 0 A-5 -5 0 0 1 10 0")); // negative radii count as positive
    }

    [Theory]
    [InlineData("M0 0 L10 10 L20", "M0,0 L10,10")]
    [InlineData("L10 10", "")]
    [InlineData("M0 0 X5 5", "M0,0")]
    [InlineData("M0 0 A1 1 0 2 1 5 5", "M0,0")]
    [InlineData("M0 0 L", "M0,0")]
    public void AnErrorKeepsWhatCameBeforeIt(string data, string expected)
    {
        var segments = SvgImportPathData.Parse(data, out var error);
        Assert.NotNull(error);
        Assert.StartsWith("stops at character", error, StringComparison.Ordinal);
        Assert.Equal(expected, SvgImportPathData.Write(segments, 3, evenOdd: true));
    }

    [Theory]
    [InlineData(0, "M1,2 L-3,0")]
    [InlineData(1, "M1.2,1.6 L-3.4,0")]
    [InlineData(4, "M1.2346,1.5555 L-3.4,-0.0001")]
    public void NumbersAreRoundedToTheChosenDecimals(int decimals, string expected)
    {
        var segments = SvgImportPathData.Parse("M1.23456 1.55549 L-3.4 -0.0001", out _);
        Assert.Equal(expected, SvgImportPathData.Write(segments, decimals, evenOdd: true));
    }

    [Fact]
    public void NonzeroIsMarkedAndEvenOddIsWpfsDefault()
    {
        var segments = SvgImportPathData.Parse("M0 0 L1 1", out _);
        Assert.Equal("F1 M0,0 L1,1", SvgImportPathData.Write(segments, 2, evenOdd: false));
        Assert.Equal("M0,0 L1,1", SvgImportPathData.Write(segments, 2, evenOdd: true));
    }

    [Fact]
    public void ArcsStayArcsUnderSimilarityAndBecomeCurvesUnderSkew()
    {
        var segments = SvgImportPathData.Parse("M0 0 A5 5 0 0 1 10 0", out _);
        var scaled = SvgImportPathData.Transform(segments, new SvgImportMatrix(2, 0, 0, 2, 1, 1));
        Assert.Equal("M1,1 A10,10 0 0 1 21,1", SvgImportPathData.Write(scaled, 3, true));
        var mirrored = SvgImportPathData.Transform(segments, new SvgImportMatrix(1, 0, 0, -1, 0, 0));
        Assert.Equal("M0,0 A5,5 0 0 0 10,0", SvgImportPathData.Write(mirrored, 3, true));
        var rotated = SvgImportPathData.Transform(segments, SvgImportMatrix.Parse("rotate(90)")!.Value);
        Assert.Equal("M0,0 A5,5 90 0 1 0,10", SvgImportPathData.Write(rotated, 3, true));
        var skewed = SvgImportPathData.Transform(segments, SvgImportMatrix.Parse("skewX(30)")!.Value);
        Assert.All(skewed.Skip(1), segment => Assert.Equal('C', segment.Command));
        Assert.Equal(10, skewed[^1].Values[4], 6);
        Assert.Equal(0, skewed[^1].Values[5], 6);
    }

    [Fact]
    public void ArcToCubicsEndsExactlyAtTheEndPointAndStaysOnTheCircle()
    {
        var cubics = SvgImportPathData.ArcToCubics(0, 0, 5, 5, 0, false, true, 10, 0);
        Assert.Equal(2, cubics.Count); // a half circle is two quarter curves
        Assert.Equal(10, cubics[^1][4], 9);
        Assert.Equal(0, cubics[^1][5], 9);
        var middle = cubics[0];
        Assert.Equal(5, Math.Sqrt(Math.Pow(middle[4] - 5, 2) + Math.Pow(middle[5], 2)), 6);
    }

    [Fact]
    public void PolylinePointsAcceptCommasSpacesAndDropAnOddNumber()
    {
        var segments = SvgImportPathData.Polyline("0,0 10,0 10 10 5", closed: true, out var odd);
        Assert.True(odd);
        Assert.Equal("M0,0 L10,0 10,10 Z", SvgImportPathData.Write(segments, 2, true));
    }
}
