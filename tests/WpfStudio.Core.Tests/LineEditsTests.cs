using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

public sealed class LineEditsTests
{
    [Fact]
    public void SortsWithoutRegardToCaseOrIndentation()
    {
        Assert.Equal(["  alpha", "Beta", "    gamma"], LineEdits.Sort(["    gamma", "Beta", "  alpha"]));
        Assert.Equal(["    gamma", "Beta", "  alpha"], LineEdits.Sort(["Beta", "  alpha", "    gamma"], descending: true));
    }

    [Fact]
    public void RemovesRepeatedLinesButNotBlankOnes() =>
        Assert.Equal(["a", "", "b", ""], LineEdits.RemoveDuplicates(["a", "", "b", "", "a", "  b"]));

    [Theory]
    [InlineData(new[] { "    var total =", "        price * count;" }, "    var total = price * count;")]
    [InlineData(new[] { "Call(", "    first,", "    second", ");" }, "Call(first, second);")]
    [InlineData(new[] { "items", "    .Where(x)", "    .ToList();" }, "items.Where(x).ToList();")]
    [InlineData(new[] { "one", "", "two" }, "one two")]
    [InlineData(new[] { "    // This goes on", "    // over two lines." }, "    // This goes on over two lines.")]
    [InlineData(new[] { "    /// Text", "    /// (more)" }, "    /// Text (more)")]
    [InlineData(new[] { "// see", "// /etc/hosts" }, "// see /etc/hosts")]
    public void JoinsLines(string[] lines, string expected) => Assert.Equal(expected, LineEdits.Join(lines, "//").Text);

    [Fact]
    public void ADotEndsASentenceInText() => Assert.Equal("One sentence. Another about .NET.", LineEdits.Join(["One sentence.", "Another about", ".NET."]).Text);

    [Fact]
    public void SaysWhereTheLastBreakWas()
    {
        var (text, join) = LineEdits.Join(["a = b", "    + c"]);
        Assert.Equal("a = b + c", text);
        Assert.Equal("a = b".Length, join);
    }
}
