using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

public sealed class SpellableTextTests
{
    [Theory]
    [InlineData("// Recieve the text.\nvar receive = 1;", "Recieve text")]
    [InlineData("/* Several\n   linse here. */", "Several linse here")]
    [InlineData("var text = \"// not a coment\"; var other = @\"c:\\\"; // but this is one", "this")]
    // Names of the code, in any case and as a part of a longer one.
    [InlineData("// The toolbar gives its place to wrapped rowz.\nclass ToolbarRow { bool Wrapped; }", "gives place rowz")]
    // Paths, addresses, code and markup.
    [InlineData("// Look at src/Strangr/file.cs or https://exampel.com/wrod, `sompe code` and Some.Thing", "Look")]
    [InlineData("/// <summary>Shows <see cref=\"Whatevr\"/> and <c>codde</c> togther.</summary>", "Shows togther")]
    [InlineData("// var totl = Compute(itms);\n// if (usedd) {", "")]
    // Names of people and products inside a sentence, initials and words with a capital inside.
    [InlineData("// Asked by Colton for WpfStudio and XAML. Speling matters.", "Asked Speling matters")]
    [InlineData("// a well-knwon thing that doesn't break", "well knwon thing that doesn't break")]
    [InlineData("// The worktree's enums and csproj are the libary's", "libary")]
    public void OnlyTheProseOfCommentsIsRead(string code, string expected) => Assert.Equal(expected, Words(code, ".cs"));

    [Theory]
    [InlineData("<Button Content=\"Sav the file\" Command=\"{Binding SavCommand}\" ToolTip=\"{Binding Whatevr}\" />", "file")]
    [InlineData("<TextBlock Text=\"Recieved mesages\" /><!-- Shown whlie loading -->", "Recieved mesages Shown whlie loading")]
    public void AViewsTextsAndCommentsAreRead(string markup, string expected) => Assert.Equal(expected, Words(markup, ".xaml"));

    [Fact]
    public void MarkdownIsReadWithoutItsCode() =>
        Assert.Equal("Some headng Text with link here", Words("# Some headng\n\nText with inline `codde`, a [link](http://exampel.com).\n\n```csharp\nvar notthis = 1;\n```\n\nAnd here", ".md"));

    [Fact]
    public void AWordIsWhereItSaysItIs()
    {
        const string code = "class A\n{\n    /// <summary>One <b>speling</b> mistake.</summary>\n    int B; // and anothr\n}\n";
        var words = SpellableText.Find(code, ".cs");
        Assert.All(words, word => Assert.Equal(word.Text, code.Substring(word.Offset, word.Text.Length)));
        Assert.Contains(words, word => word.Text == "speling");
        Assert.Contains(words, word => word.Text == "anothr");
    }

    private static string Words(string text, string extension) => string.Join(' ', SpellableText.Find(text, extension).Select(word => word.Text));
}
