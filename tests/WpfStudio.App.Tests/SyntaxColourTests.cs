using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using WpfStudio.App.Controls;

namespace WpfStudio.App.Tests;

public sealed class SyntaxColourTests
{
    [Theory]
    [InlineData("public sealed class A { int a; string b; bool c = true; object d = null; }", "public sealed class int string bool true object null")]
    [InlineData("public record Point(int X); record struct Pair;", "public record int record struct")]
    [InlineData("int X { get; init; }", "int get init")]
    [InlineData("var other = point with { X = 1 };", "var with")]
    [InlineData("if (x is not null and > 5 or Shape) return;", "if is not null and or return")]
    [InlineData("public required string Name;", "public required string")]
    // The same words as names.
    [InlineData("var record = file.with(init, required);", "var")]
    public void KeywordsHaveOneColour(string code, string keywords)
    {
        var definition = SyntaxHighlightingSelector.For("Sample.cs")!;
        var keyword = Assert.IsAssignableFrom<HighlightingBrush>(definition.GetNamedColor("Keywords").Foreground).ToString();
        var line = new DocumentHighlighter(new TextDocument(code), definition).HighlightLine(1);
        var found = line.Sections.Where(section => section.Color.Foreground?.ToString() == keyword).Select(section => code.Substring(section.Offset, section.Length).Trim());
        Assert.Equal(keywords, string.Join(' ', found));
        Assert.All(line.Sections, section => Assert.Null(section.Color.FontWeight));
    }

    [Fact]
    public void ForCSharpLeavesPunctuationInTheColourOfTheText()
    {
        var definition = SyntaxHighlightingSelector.For("Sample.cs");

        Assert.NotNull(definition);
        Assert.Null(definition.GetNamedColor("Punctuation").Foreground);
    }
}
