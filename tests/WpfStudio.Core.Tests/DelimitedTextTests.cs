using System.Diagnostics;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

public sealed class DelimitedTextTests
{
    [Theory]
    [InlineData("a,b\n1,2", "a;b / 1;2")]
    [InlineData("a,b\r\n1,2\r\n", "a;b / 1;2")]
    [InlineData("a,b\r1,2", "a;b / 1;2")]
    [InlineData("\"a,1\",\"say \"\"hi\"\"\"\nx,", "a,1;say \"hi\" / x;")]
    [InlineData("\"two\r\nlines\",b\n1,2", "two\r\nlines;b / 1;2")]
    [InlineData("a,b\n\n1,2\n   \n", "a;b / 1;2 /    ")]
    [InlineData("a,5\" pipe\n\"x\"y,2", "a;5\" pipe / xy;2")]
    [InlineData(",\n,", "; / ;")]
    [InlineData("\uFEFFa,b", "a;b")]
    [InlineData("", "")]
    public void ValuesAreReadAsWritten(string text, string expected) =>
        Assert.Equal(expected, string.Join(" / ", DelimitedText.Parse(text).Rows.Select(row => string.Join(';', row.Cells))));

    [Theory]
    [InlineData("a;b;c\n1,5;2;3\n2,5;3;4", ';')]
    [InlineData("a\tb\n1\t2,3", '\t')]
    [InlineData("a|b\n1|2", '|')]
    [InlineData("name,note\nx,\"a;b;c\"\ny,\"d;e;f\"", ',')]
    [InlineData("just one column\nof words", ',')]
    [InlineData("sep=|\na,b|c\n", '|')]
    public void TheSeparatorIsFound(string text, char expected) => Assert.Equal(expected, DelimitedText.Parse(text).Delimiter);

    [Fact]
    public void ASeparatorLineIsNotARow()
    {
        var table = DelimitedText.Parse("sep=;\r\na;b\r\n1;2");
        Assert.Equal(["a", "b"], table.Rows[0].Cells);
        Assert.Equal(2, table.Rows[0].Line);
    }

    [Fact]
    public void AGivenSeparatorIsUsedAsItIs() => Assert.Equal(["a,b", "c"], DelimitedText.Parse("a,b\tc", '\t').Rows[0].Cells);

    [Theory]
    [InlineData("Name,Age\nAda,36", true)]
    [InlineData("1,2\n3,4", false)]
    [InlineData("Ada,36\nBob,40", false)]
    [InlineData("Name,\nAda,36", false)]
    [InlineData("Name,Name\nAda,Bob", false)]
    [InlineData("2024-01-02,x\n2024-01-03,y", false)]
    [InlineData("Name,Age", false)]
    public void AHeaderIsToldFromData(string text, bool expected) => Assert.Equal(expected, DelimitedText.Parse(text).HasHeader);

    [Fact]
    public void RowsKnowTheirLinesAndMayDifferInLength()
    {
        var table = DelimitedText.Parse("a,b\n\"x\ny\",2,3\n\nlast");
        Assert.Equal([1, 2, 5], table.Rows.Select(row => row.Line));
        Assert.Equal(3, table.ColumnCount);
        Assert.Equal("", table.Rows[2][2]);
        Assert.False(table.IsCut);
        Assert.False(table.HasUnclosedQuote);
    }

    [Fact]
    public void RowsBeyondTheLimitAreLeftOutAndSaidToBe()
    {
        Assert.True(DelimitedText.Parse("1\n2\n3", maximumRows: 2) is { IsCut: true, Rows.Count: 2 });
        Assert.True(DelimitedText.Parse("1\n2\n", maximumRows: 2) is { IsCut: false, Rows.Count: 2 });
    }

    [Fact]
    public void AQuoteThatIsNeverClosedIsReported() => Assert.True(DelimitedText.Parse("a,b\n\"1,2\n3,4") is { HasUnclosedQuote: true, Rows.Count: 2 });

    [Theory]
    [InlineData("\"")]
    [InlineData(",")]
    [InlineData("\"a\"b")]
    [InlineData("a\n")]
    [InlineData("\n")]
    public void HostileTextIsReadInBoundedTime(string piece)
    {
        var clock = Stopwatch.StartNew();
        _ = DelimitedText.Parse(string.Concat(Enumerable.Repeat(piece, 2_000_000 / piece.Length)));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(8), $"Took {clock.Elapsed}.");
    }
}
