using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

public sealed class DocumentationCommentTests
{
    [Fact]
    public void ScanOneLineCommentIsFoundThoughItDoesNotFold()
    {
        const string text = "class C\n{\n    /// <summary>One line.</summary>\n    int _a;\n}\n";

        var scan = CSharpFolding.Scan(text);

        Assert.Equal("/// <summary>One line.</summary>", Text(text, Assert.Single(scan.Documentation)));
        Assert.DoesNotContain(scan.Regions, region => region.Title.StartsWith("///", StringComparison.Ordinal));
    }

    [Fact]
    public void ScanSlashesInAStringAreNoComment() =>
        Assert.Empty(CSharpFolding.Scan("var text = \"\"\"\n    // not here\n    \"\"\";\n").Documentation);

    [Theory]
    [InlineData("int _a;")]
    [InlineData("[Fact]\n    int _a;")]
    [InlineData("[Text(\"]\")] [Other]\n    int _a;")]
    [InlineData("[Text(\n        @\"a]\"\"b\")]\n    int _a;")]
    [InlineData("\n#if DEBUG\n    int _a;")]
    [InlineData("// Not about the member.\n    int _a;")]
    public void DeclarationOfAttributesAndDirectivesBetweenArePassedOver(string below)
    {
        var text = $"class C\n{{\n    /// Words.\n    {below}\n}}\n";
        var comment = Assert.Single(CSharpFolding.Scan(text).Documentation);

        Assert.Equal(text.IndexOf("int _a", StringComparison.Ordinal), DocumentationComments.DeclarationOf(text, comment));
    }

    [Theory]
    [InlineData("class C\n{\n    /// Words.\n}\n")]
    [InlineData("/// Words.")]
    public void DeclarationOfNothingBelowIsNull(string text) =>
        Assert.Null(DocumentationComments.DeclarationOf(text, CSharpFolding.Scan(text).Documentation.Single()));

    [Theory]
    [InlineData("/// <summary>\r\n    /// Words here.\r\n    /// </summary>", "Words here.")]
    [InlineData("/// <summary>Words here.</summary>", "Words here.")]
    [InlineData("/// Words here.", "Words here.")]
    [InlineData("/// <inheritdoc/>\r\n    /// <remarks></remarks>", "\r\n")]
    public void WordsOfStartsBehindTheTags(string comment, string expected)
    {
        var text = $"    {comment}\r\n    int _a;";

        var words = DocumentationComments.WordsOf(text, CSharpFolding.Scan(text).Documentation.Single());

        Assert.StartsWith(expected, text[words..], StringComparison.Ordinal);
    }

    private static string Text(string text, DocumentationComment comment) => text[comment.Start..comment.End];
}
