using WpfStudio.Core.Formatting;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

/// <summary>What a save may not alter: XML and XAML content, and the rules for unknown literals.</summary>
public sealed class SaveProtectionTests
{
    private static readonly SaveWhitespaceRules TrimLf = new(true, true, "\n");

    private static string Tidy(string text, SaveWhitespaceRules rules, TextProtection protection) =>
        WhitespaceCleanup.Apply(text, SaveWhitespace.Edits(text, rules, protection));

    private static string TidyXml(string text, SaveWhitespaceRules rules)
    {
        var spans = XmlProtectedText.Read(text);
        Assert.NotNull(spans);
        return Tidy(text, rules, TextProtection.Read(spans));
    }

    [Fact]
    public void PreservedXamlContentCdataCommentsAndAttributeValuesKeepEveryCharacter()
    {
        const string text = "<Grid>  \r\n"
            + "  <TextBlock xml:space=\"preserve\">a  \r\n\tb\t\r\n</TextBlock>  \r\n"
            + "  <Script><![CDATA[x   \r\ny\t]]></Script>\r\n"
            + "  <!-- note   \r\n  more\t -->\r\n"
            + "  <Button Tag=\"one   \r\ntwo\t\" />   \r\n"
            + "</Grid>";
        string expected = "<Grid>\n"
            + "  <TextBlock xml:space=\"preserve\">a  \r\n\tb\t\r\n</TextBlock>\n"
            + "  <Script><![CDATA[x   \r\ny\t]]></Script>\n"
            + "  <!-- note   \r\n  more\t -->\n"
            + "  <Button Tag=\"one   \r\ntwo\t\" />\n"
            + "</Grid>\n";
        Assert.Equal(expected, TidyXml(text, TrimLf));
    }

    [Fact]
    public void PreserveIsInheritedAndEndsWithItsElement()
    {
        const string text = "<Doc><Root xml:space=\"preserve\"><Child>a  \n</Child>  \n</Root>  \n<Other>b  \n</Other></Doc>";
        Assert.Equal("<Doc><Root xml:space=\"preserve\"><Child>a  \n</Child>  \n</Root>\n<Other>b\n</Other></Doc>\n", TidyXml(text, TrimLf));
    }

    [Theory]
    [InlineData("<Grid><!-- open  \n")]
    [InlineData("<Grid Tag=\"open  \n")]
    [InlineData("<Grid>\n<Button>\n</Grid>")]
    [InlineData("<Grid>  \n")]
    [InlineData("<Grid><![CDATA[x  \n</Grid>")]
    public void MarkupThatCannotBeReadWithCertaintyIsUnknown(string text) => Assert.Null(XmlProtectedText.Read(text));

    [Fact]
    public void WhenLiteralsAreUnknownNothingIsTrimmedOrConvertedAndTheEndIsKeptUnlessSafe()
    {
        const string text = "a  \r\nb\t";
        var noReader = TextProtection.Unreadable("no reader", endIsSafe: true);
        var broken = TextProtection.Unreadable("syntax errors", endIsSafe: false);
        Assert.Equal("a  \r\nb\t\r\n", Tidy(text, TrimLf with { LineEnding = null }, noReader));
        Assert.Equal(text, Tidy(text, TrimLf, broken));
        Assert.Equal(text + "\r\n\r\n", Tidy(text + "\r\n\r\n", new(true, false, null), noReader));
        Assert.True(TrimLf.IsLimitedBy(broken));
        Assert.False(new SaveWhitespaceRules(false, true, null).IsLimitedBy(noReader));
        Assert.False(TrimLf.IsLimitedBy(TextProtection.Plain));
    }

    [Fact]
    public void ProtectedLineBreaksKeepTheirEndingButLoseTrailingSpaces()
    {
        const string text = "/* a   \r\n b */  \r\nc\r\n";
        int end = text.IndexOf("*/", StringComparison.Ordinal) + 2;
        var protection = TextProtection.Read(new([], [new TextSpan(0, end)]));
        Assert.Equal("/* a\r\n b */\nc\n", Tidy(text, TrimLf, protection));
    }

    [Fact]
    public void ALiteralThatEndsExactlyAtTheLineEndLeavesTheNextLineFree()
    {
        const string text = "x = \"a  \"\ny  \n";
        var protection = TextProtection.Read(new([new TextSpan(4, 9)], []));
        Assert.Equal("x = \"a  \"\ny\n", Tidy(text, TrimLf, protection));
    }

    [Fact]
    public void AFinalNewlineRemovalStopsAtProtectedText()
    {
        const string text = "a\n<!-- x\n\n";
        var protection = TextProtection.Read(new([new TextSpan(2, text.Length)], []));
        Assert.Equal(text, Tidy(text, new(true, false, null), protection));
    }
}
