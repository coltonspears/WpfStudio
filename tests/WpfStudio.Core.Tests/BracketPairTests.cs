using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

public sealed class BracketPairTests
{
    // The level of each bracket under it, or a dot for one that has no partner or is part of a string or a comment.
    private static string Levels(string text, bool csharp = true)
    {
        var levels = text.Select(character => character is '(' or ')' or '[' or ']' or '{' or '}' ? '.' : character == '\n' ? '\n' : ' ').ToArray();
        foreach (var bracket in BracketPairs.Find(text, csharp)) levels[bracket.Offset] = (char)('0' + bracket.Level);
        return new string(levels).TrimEnd();
    }

    [Theory]
    [InlineData("Run(items[0], x => { })",
                "   0     1 1       1 10")]
    [InlineData("a(b)(c)",
                " 0 00 0")]
    [InlineData("if (a[0) b(c)",
                "   0 . 0  0 0")]
    [InlineData("a) + (b)",
                " .   0 0")]
    [InlineData("f(\")\", ')', \"\\\")\")",
                " 0 .    .      . 0")]
    [InlineData("f(@\"\"\")\", $\"{a[0]}\")",
                " 0    .     . . .. 0")]
    [InlineData("f(\"\"\" ) \" ( \"\"\")",
                " 0    .   .    0")]
    [InlineData("f(/* ) */ a) // (",
                " 0   .     0    .")]
    public void ABracketKnowsHowDeepItIsNested(string text, string levels) => Assert.Equal(levels, Levels(text));

    [Fact]
    public void ADirectiveIsNotCode()
    {
        const string text = "class A\n{\n    #region Loading (slow\n    void B() { }\n    #endregion\n}";
        Assert.Equal("\n0\n                    .\n          11 1 1\n\n0", string.Join('\n', Levels(text).Split('\n').Select(line => line.TrimEnd())));
    }

    [Fact]
    public void OutsideCSharpAHashIsAName() =>
        Assert.Equal("       0            0", Levels("#title { color: red }", csharp: false));

    [Fact]
    public void AnUnfinishedStringEndsWithItsLine()
    {
        const string text = "f(\"a);\n#if B (\ng()";
        Assert.Equal(["(", ")"], BracketPairs.Find(text).Select(bracket => text.Substring(bracket.Offset, 1)));
    }

    [Fact]
    public void PartnersPointAtEachOther()
    {
        var pairs = BracketPairs.Find("a(b[c], { d })").ToDictionary(pair => pair.Offset);
        Assert.Equal(6, pairs.Count);
        Assert.All(pairs.Values, pair => Assert.Equal(pair.Offset, pairs[pair.Partner].Partner));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"")]
    [InlineData("'")]
    [InlineData("$")]
    [InlineData("@\"")]
    [InlineData("$@")]
    [InlineData("/*")]
    [InlineData("#")]
    [InlineData("}")]
    public void TextThatStopsHalfwayIsNoTrouble(string text) => Assert.Empty(BracketPairs.Find(text));
}
