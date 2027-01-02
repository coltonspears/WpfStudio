using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using WpfStudio.App.Features.Documents;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The colours of F#.
/// </summary>
public sealed class FSharpColoringTests
{
    [Theory]
    [InlineData("let square x = x * x // done", "let", "Keyword")]
    [InlineData("let square x = x * x // done", "square", "Function")]
    [InlineData("let square x = x * x // done", "// done", "Comment")]
    [InlineData("let total = orders |> List.sumBy price", "total", null)]
    [InlineData("let total = orders |> List.sumBy price", "sumBy", "Function")]
    [InlineData("let multiply = (*) // all", "(*)", null)]
    [InlineData("let x = (* not (*) yet *) 5", "not", "Comment")]
    [InlineData("type Order = { Price: decimal; Kind: Kind }", "Order", "Type")]
    [InlineData("type Order = { Price: decimal; Kind: Kind }", "decimal", "Type")]
    [InlineData("let first (items: 'T list) = items'", "'T", "Type")]
    [InlineData("let first (items: 'T list) = items'", "items'", null)]
    [InlineData("let letter = '\\n'", "'\\n'", "String")]
    [InlineData("let price = 2.80m", "2.80m", "Number")]
    [InlineData("let some = [ 1..5 ]", "5", "Number")]
    [InlineData("printfn \"a \\\" b\" 3", "b\"", "String")]
    [InlineData("printfn \"a \\\" b\" 3", "3", "Number")]
    [InlineData("let path = @\"C:\\\" + name", "name", null)]
    [InlineData("[<EntryPoint>] let main args = 0", "EntryPoint", "Attribute")]
    [InlineData("#r \"nuget: FSharp.Data\"", "#r", "Directive")]
    [InlineData("let! page = async { return 1 }", "let!", "Keyword")]
    [InlineData("let! page = async { return 1 }", "async", "Keyword")]
    public void PartHasItsColor(string line, string part, string? color)
    {
        var highlighter = new DocumentHighlighter(new TextDocument(line), OwnHighlighting.For(OwnHighlighting.FSharp));
        var at = line.LastIndexOf(part, StringComparison.Ordinal);

        var sections = highlighter
            .HighlightLine(1)
            .Sections
            .Where(section => section.Offset <= at && section.Offset + section.Length > at);

        Assert.Equal(color, sections.LastOrDefault()?.Color?.Name);
    }

    [Fact]
    public void LongTextsGoOnOnTheNextLine()
    {
        var document = new TextDocument("let text = \"\"\"one\ntwo \"quoted\"\nthree\"\"\"\nlet next = 1");
        var highlighter = new DocumentHighlighter(document, OwnHighlighting.For(OwnHighlighting.FSharp));

        Assert.Equal("String", Assert.Single(highlighter.HighlightLine(2).Sections).Color.Name);
        Assert.Equal("Keyword", highlighter.HighlightLine(4).Sections.First().Color.Name);
    }

    [Theory]
    [InlineData("Library.fs", "F#")]
    [InlineData("Library.fsi", "F# signature")]
    [InlineData("Play.fsx", "F# script")]
    public void FileIsKnownAsFSharp(string path, string label)
    {
        var type = FileTypes.For(path);

        Assert.Equal(label, type.Label);
        Assert.Equal(OwnHighlighting.FSharp, type.Highlighting);
    }
}
