using WpfStudio.LanguageServers.Protocol;
using WpfStudio.LanguageServers;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.Extensions.Tests.LanguageServers;

/// <summary>
/// How texts, places and files are written in the protocol.
/// </summary>
public sealed class ServerTextTests
{
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(3, 0, 3)]
    [InlineData(5, 1, 0)]
    [InlineData(6, 2, 0)]
    [InlineData(9, 2, 3)]
    public void PlacesInLines(int offset, int line, int character)
    {
        var lines = new TextLines("one\r\n\ntwo");

        Assert.Equal(new CodePosition(line, character), lines.PositionAt(offset));
        Assert.Equal(offset, lines.OffsetAt(new CodePosition(line, character)));
    }

    [Theory]
    [InlineData(0, 99, 3)]
    [InlineData(0, int.MaxValue, 3)]
    [InlineData(7, 0, 8)]
    [InlineData(-1, -1, 0)]
    public void PlacesOutsideTheText(int line, int character, int offset) => Assert.Equal(offset, new TextLines("one\r\ntwo").OffsetAt(new CodePosition(line, character)));

    [Theory]
    [InlineData("one", "one two", 3, 0, " two")]
    [InlineData("aaa", "aa", 2, 1, "")]
    [InlineData("a\r\nb", "a\nb", 1, 2, "\n")]
    [InlineData("x😀", "x😁", 1, 2, "😁")]
    [InlineData("", "a", 0, 0, "a")]
    public void ShortestChange(string before, string after, int start, int length, string text)
    {
        var change = TextChange.Between(before, after);

        Assert.Equal(new TextChange(start, length, text), change);
        Assert.Equal(after, before[..change.Start] + change.Text + before[(change.Start + change.Length)..]);
    }

    [Theory]
    [InlineData("max(${1:a}, $2)$0", "max(a, )")]
    [InlineData("${1:outer ${2:inner}} }", "outer inner }")]
    [InlineData("cost \\$5", "cost $5")]
    [InlineData("${TM_FILENAME}x", "x")]
    [InlineData("${1|one,two|}", "one")]
    public void TextsWithoutPlacesToFillIn(string snippet, string text) => Assert.Equal(text, SnippetText.Flatten(snippet));

    [Theory]
    [InlineData("file:///c%3A/a%20b/c.py", "c:\\a b\\c.py")]
    [InlineData("file:///C:/x.py", "C:\\x.py")]
    [InlineData("untitled:1", null)]
    [InlineData(null, null)]
    public void PathsInAddresses(string? uri, string? path) => Assert.Equal(path, FileUri.PathOf(uri));

    [Theory]
    [InlineData("**/*.py", "a.py", true)]
    [InlineData("**/*.py", "src\\lib\\a.py", true)]
    [InlineData("*.py", "src\\a.py", true)]
    [InlineData("src/*.{js,ts}", "src\\a.ts", true)]
    [InlineData("src/*.js", "src\\lib\\a.js", false)]
    [InlineData("**/.settings", "x\\asettings", false)]
    public void PatternsForFiles(string pattern, string path, bool fits) => Assert.Equal(fits, new FilePattern(pattern).Fits(path));
}
