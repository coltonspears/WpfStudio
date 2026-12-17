using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

/// <summary>What "go to line" makes of what is typed, and where in the text that is.</summary>
public sealed class LineTargetTests
{
    [Theory]
    [InlineData("12", 12, 1)]
    [InlineData(" 12 ", 12, 1)]
    [InlineData("12:5", 12, 5)]
    [InlineData("12,5", 12, 5)]
    [InlineData("12 : 5", 12, 5)]
    [InlineData("12:", 12, 1)]
    [InlineData("+3", 43, 1)]
    [InlineData("-3", 37, 1)]
    [InlineData("+3:7", 43, 7)]
    [InlineData("1", 1, 1)]
    [InlineData("482", 482, 1)]
    public void APlaceIsALineWithAnOptionalColumnOrSoManyLinesFromTheCaret(string text, int line, int column)
    {
        var target = LineTarget.Parse(text, currentLine: 40, lineCount: 482);
        Assert.Equal(new LineTarget(line, column), target);
    }

    [Theory]
    [InlineData("0", 1)]
    [InlineData("9000", 482)]
    [InlineData("-90", 1)]
    [InlineData("+9000", 482)]
    [InlineData("999999999", 482)]
    public void ALineThatDoesNotExistIsTheNearestOneThatDoes(string text, int line)
    {
        var target = LineTarget.Parse(text, currentLine: 40, lineCount: 482);
        Assert.NotNull(target);
        Assert.Equal(line, target.Value.Line);
        Assert.True(target.Value.Clamped);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("+")]
    [InlineData("-")]
    [InlineData("abc")]
    [InlineData("12x")]
    [InlineData("12:x")]
    [InlineData("1.5")]
    [InlineData("--3")]
    [InlineData("12345678901")]
    [InlineData("١٢")] // Digits of another script are not line numbers.
    public void WhatIsNotAPlaceYetIsNoTarget(string text) => Assert.Null(LineTarget.Parse(text, 40, 482));

    [Fact]
    public void AFileWithoutLinesHasNoPlaces() => Assert.Null(LineTarget.Parse("1", 1, 0));

    [Theory]
    [InlineData("Order.cs:120", "Order.cs", 120, 1)]
    [InlineData("order:120:8", "order", 120, 8)]
    [InlineData(@"C:\work\Order.cs:7", @"C:\work\Order.cs", 7, 1)]
    [InlineData(@"C:\work\Order.cs:7:3", @"C:\work\Order.cs", 7, 3)]
    [InlineData("vm : 12", "vm", 12, 1)]
    [InlineData("Order.cs:0", "Order.cs", 1, 1)]
    [InlineData("Order.cs:", "Order.cs", 0, 1)]
    [InlineData("Order.cs:120:", "Order.cs", 120, 1)]
    public void AFileNameMayEndInALine(string query, string file, int line, int column) =>
        Assert.Equal((file, line, column), LineTarget.SplitFile(query));

    [Theory]
    [InlineData("Order.cs")]
    [InlineData(@"C:\work\Order.cs")]
    [InlineData(":120")]
    [InlineData("a:b")]
    [InlineData("")]
    [InlineData("::")]
    public void ANameWithoutALineIsLeftAlone(string query) => Assert.Null(LineTarget.SplitFile(query));

    [Fact]
    public void TheOffsetStaysOnItsLine()
    {
        const string text = "one\r\ntwo two\r\n\r\nfour";
        Assert.Equal(4, LineTarget.CountLines(text));
        Assert.Equal(0, new LineTarget(1).OffsetIn(text));
        Assert.Equal(5, new LineTarget(2).OffsetIn(text));
        Assert.Equal(9, new LineTarget(2, 5).OffsetIn(text));
        // A column past the end of the line is the line's end, before its line break.
        Assert.Equal(12, new LineTarget(2, 90).OffsetIn(text));
        Assert.Equal(14, new LineTarget(3, 4).OffsetIn(text));
        Assert.Equal(text.Length, new LineTarget(4, 90).OffsetIn(text));
        // A line past the end is the last line.
        Assert.Equal(16, new LineTarget(40).OffsetIn(text));
        Assert.Equal(0, new LineTarget(1, 5).OffsetIn(""));
        Assert.Equal(1, LineTarget.CountLines(""));
        Assert.Equal(2, LineTarget.CountLines("a\n"));
        Assert.Equal(2, new LineTarget(2).OffsetIn("a\n"));
    }
}
