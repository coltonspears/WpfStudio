using WpfStudio.Core.Debugging.DebugVisualiser;

namespace WpfStudio.Core.Tests;

/// <summary>Reading the string literals debuggers print back into text, laying out JSON and XML, and which rows get a visualiser.</summary>
public sealed class DebugVisualiserTextTests
{
    [Theory]
    [InlineData("\"plain\"", "plain")]
    [InlineData("\"\"", "")]
    [InlineData("\"a\\nb\"", "a\nb")]
    [InlineData("\"a\\r\\nb\"", "a\r\nb")]
    [InlineData("\"tab\\there\"", "tab\there")]
    [InlineData("\"say \\\"hi\\\"\"", "say \"hi\"")]
    [InlineData("\"C:\\\\Program Files\\\\App\"", "C:\\Program Files\\App")]
    [InlineData("\"nul\\0bell\\abs\\bff\\fvt\\v\"", "nul\0bell\abs\bff\fvt\v")]
    [InlineData("\"it\\'s\"", "it's")]
    [InlineData("\"\\u00e9t\\u00E9\"", "été")]
    [InlineData("\"\\U0001F600\"", "\U0001F600")]
    [InlineData("\"\\x41\\x42C\"", "A\u042C")]
    [InlineData("\"\\x41 \"", "A ")]
    [InlineData("\"\\e[0m\"", "\u001b[0m")]
    [InlineData("\"été — 😀\"", "été — 😀")] // netcoredbg prints every other character as it is
    [InlineData("\"unknown \\q escape\"", "unknown \\q escape")]
    [InlineData("  \"padded\"  ", "padded")]
    [InlineData("$\"interpolated\"", "interpolated")]
    public void RegularLiteralsAreUnescaped(string shown, string text)
    {
        var value = DebugVisualiserLiteral.Parse(shown);
        Assert.NotNull(value);
        Assert.Equal(text, value.Text);
        Assert.False(value.IsCut);
    }

    [Theory]
    [InlineData("@\"C:\\temp\\file.txt\"", "C:\\temp\\file.txt")]
    [InlineData("@\"say \"\"hi\"\"\"", "say \"hi\"")]
    [InlineData("@\"two\nlines\"", "two\nlines")]
    [InlineData("$@\"x\"", "x")]
    [InlineData("@$\"y\"", "y")]
    public void VerbatimLiteralsKeepBackslashesAndDoubleQuotes(string shown, string text)
    {
        var value = DebugVisualiserLiteral.Parse(shown);
        Assert.Equal(new DebugVisualiserString(text, false), value);
    }

    [Fact]
    public void RawLiteralsTakeOffTheClosingLinesIndentation()
    {
        Assert.Equal(new DebugVisualiserString("{ \"a\": \"\"\"b\" }", false), DebugVisualiserLiteral.Parse("\"\"\"\"{ \"a\": \"\"\"b\" }\"\"\"\""));
        Assert.Equal(new DebugVisualiserString("one\n  two", false), DebugVisualiserLiteral.Parse("\"\"\"\n    one\n      two\n    \"\"\""));
        Assert.Equal(new DebugVisualiserString("one\r\ntwo", false), DebugVisualiserLiteral.Parse("\"\"\"\r\n  one\r\n  two\r\n  \"\"\""));
    }

    [Theory]
    [InlineData("\"the start of a long", "the start of a long")]
    [InlineData("\"the start of a long...", "the start of a long")]
    [InlineData("\"the start of a long…", "the start of a long")]
    [InlineData("\"the start\"...", "the start")]
    [InlineData("\"the start\" …", "the start")]
    [InlineData("@\"verbatim start…", "verbatim start")]
    [InlineData("\"\"\"raw start", "raw start")]
    [InlineData("\"ends in a backslash\\", "ends in a backslash\\")]
    public void ACutValueIsMarkedCutWithoutItsEllipsis(string shown, string text)
    {
        var value = DebugVisualiserLiteral.Parse(shown);
        Assert.NotNull(value);
        Assert.Equal(text, value.Text);
        Assert.True(value.IsCut);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("42")]
    [InlineData("{Shop.Order}")]
    [InlineData("'c'")]
    public void ValuesThatAreNotStringLiteralsAreNotRead(string? shown) => Assert.Null(DebugVisualiserLiteral.Parse(shown));

    [Theory]
    [InlineData("plain", "\"plain\"")]
    [InlineData("a\nb\r\n\tc", "\"a\\nb\\r\\n\\tc\"")]
    [InlineData("say \"hi\" \\ there", "\"say \\\"hi\\\" \\\\ there\"")]
    [InlineData("\0\a\b\f\v", "\"\\0\\a\\b\\f\\v\"")]
    [InlineData("\u0001\u2028", "\"\\u0001\\u2028\"")]
    [InlineData("été 😀", "\"été 😀\"")]
    public void TextIsWrittenAsACSharpLiteral(string text, string literal)
    {
        Assert.Equal(literal, DebugVisualiserLiteral.ToCSharpLiteral(text));
        Assert.Equal(text, DebugVisualiserLiteral.Parse(literal)!.Text);
    }

    [Fact]
    public void ALoneSurrogateIsEscaped() => Assert.Equal("\"\\ud800 lone\"", DebugVisualiserLiteral.ToCSharpLiteral("\ud800 lone"));

    [Theory]
    [InlineData("{\"a\":1}", DebugVisualiserTextFormat.Json)]
    [InlineData("  [1, 2, 3]  ", DebugVisualiserTextFormat.Json)]
    [InlineData("[{\"a\":1}]", DebugVisualiserTextFormat.Json)]
    [InlineData("[]", DebugVisualiserTextFormat.Json)]
    [InlineData("{ not json }", DebugVisualiserTextFormat.Json)] // looks like JSON: picked, so its error is shown
    [InlineData("[Information] Started", DebugVisualiserTextFormat.Text)]
    [InlineData("<root><a/></root>", DebugVisualiserTextFormat.Xml)]
    [InlineData("<?xml version=\"1.0\"?><root/>", DebugVisualiserTextFormat.Xml)]
    [InlineData("<!-- note --><root/>", DebugVisualiserTextFormat.Xml)]
    [InlineData("< 3 and > 1", DebugVisualiserTextFormat.Text)]
    [InlineData("SELECT * FROM Orders", DebugVisualiserTextFormat.Text)]
    [InlineData("{", DebugVisualiserTextFormat.Text)]
    [InlineData("", DebugVisualiserTextFormat.Text)]
    public void TheFormatIsDetectedFromTheText(string text, DebugVisualiserTextFormat format) => Assert.Equal(format, DebugVisualiserFormat.Detect(text));

    [Fact]
    public void ACutValueIsJudgedByItsStart()
    {
        Assert.Equal(DebugVisualiserTextFormat.Json, DebugVisualiserFormat.Detect("{\"items\": [1, 2", isCut: true));
        Assert.Equal(DebugVisualiserTextFormat.Xml, DebugVisualiserFormat.Detect("<root><item>", isCut: true));
        Assert.Equal(DebugVisualiserTextFormat.Text, DebugVisualiserFormat.Detect("{\"items\": [1, 2"));
    }

    [Fact]
    public void JsonIsIndentedKeepingTextAndNumbersAsWritten()
    {
        var formatted = DebugVisualiserFormat.Json("{\"name\":\"Zoë <b>\",\"total\":1.50,\"items\":[1,2],\"empty\":{}, // note\n\"last\":null,}");
        Assert.True(formatted.IsValid);
        Assert.Equal("{\n  \"name\": \"Zoë <b>\",\n  \"total\": 1.50,\n  \"items\": [\n    1,\n    2\n  ],\n  \"empty\": {},\n  \"last\": null\n}", formatted.Text);
    }

    [Fact]
    public void InvalidJsonSaysWhereAndKeepsTheText()
    {
        const string text = "{\n  \"a\": 1,\n  \"b\": oops\n}";
        var formatted = DebugVisualiserFormat.Json(text);
        Assert.False(formatted.IsValid);
        Assert.Equal(text, formatted.Text);
        Assert.Equal(3, formatted.Line);
        Assert.Equal(8, formatted.Column);
        Assert.StartsWith("Not valid JSON at line 3, column 8: ", formatted.Error);
    }

    [Fact]
    public void XmlIsIndentedKeepingItsDeclaration()
    {
        var formatted = DebugVisualiserFormat.Xml("<?xml version=\"1.0\" encoding=\"utf-8\"?><order id=\"1\"><!-- c --><line sku=\"A&amp;B\">Two &lt; three</line><empty/></order>");
        Assert.True(formatted.IsValid);
        Assert.Equal("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<order id=\"1\">\n  <!-- c -->\n  <line sku=\"A&amp;B\">Two &lt; three</line>\n  <empty />\n</order>", formatted.Text);
        Assert.Equal("<a>\n  <b />\n</a>", DebugVisualiserFormat.Xml("<a>   <b/>  </a>").Text);
    }

    [Fact]
    public void InvalidXmlSaysWhereAndKeepsTheText()
    {
        const string text = "<a>\n<b></c>\n</a>";
        var formatted = DebugVisualiserFormat.Xml(text);
        Assert.False(formatted.IsValid);
        Assert.Equal(text, formatted.Text);
        Assert.Equal(2, formatted.Line);
        Assert.StartsWith("Not valid XML at line 2, column ", formatted.Error);
    }

    [Fact]
    public void XmlWithADocumentTypeIsReadWithoutExpandingIt()
    {
        const string text = "<!DOCTYPE lol [<!ENTITY lol \"lol\"><!ENTITY lol2 \"&lol;&lol;&lol;\">]><root>x</root>";
        var formatted = DebugVisualiserFormat.Xml(text);
        Assert.True(formatted.IsValid);
        Assert.Equal("<root>x</root>", formatted.Text);
    }

    [Fact]
    public void TextAndRawAreShownAsTheyAre()
    {
        Assert.Equal(new DebugVisualiserFormatted("{a"), DebugVisualiserFormat.Apply("{a", DebugVisualiserTextFormat.Text));
        Assert.Equal(new DebugVisualiserFormatted("\"x\""), DebugVisualiserFormat.Apply("\"x\"", DebugVisualiserTextFormat.Raw));
    }

    [Theory]
    [InlineData("string", "\"hello\"", false, DebugVisualiserKind.Text)]
    [InlineData("System.String", "\"a\\nb\"", false, DebugVisualiserKind.Text)]
    [InlineData("string {System.String}", "\"x\"", false, DebugVisualiserKind.Text)]
    [InlineData("string", "\"\"", false, DebugVisualiserKind.None)]
    [InlineData("string", "null", false, DebugVisualiserKind.None)]
    [InlineData("int", "42", false, DebugVisualiserKind.None)]
    [InlineData("int[]", "{int[3]}", true, DebugVisualiserKind.Table)]
    [InlineData("int[,]", "{int[2, 2]}", true, DebugVisualiserKind.Table)]
    [InlineData("int[]", "{int[0]}", false, DebugVisualiserKind.None)]
    [InlineData("System.Collections.Generic.List<Shop.Order>", "{System.Collections.Generic.List<Shop.Order>}", true, DebugVisualiserKind.Table)]
    [InlineData("System.Collections.Generic.Dictionary<string, int>", "{System.Collections.Generic.Dictionary<string, int>}", true, DebugVisualiserKind.Table)]
    [InlineData("System.Collections.ObjectModel.ObservableCollection<int>", "{…}", true, DebugVisualiserKind.Table)]
    [InlineData("System.Collections.Generic.Dictionary<string, int>.KeyCollection", "{…}", true, DebugVisualiserKind.Table)]
    [InlineData("System.Collections.Generic.IEnumerable<int>", "{…}", true, DebugVisualiserKind.Table)]
    [InlineData("Shop.OrderList", "{Shop.OrderList}", true, DebugVisualiserKind.Table)]
    [InlineData("Shop.Order", "{Shop.Order}", true, DebugVisualiserKind.None)]
    [InlineData("Shop.Playlist", "{Shop.Playlist}", true, DebugVisualiserKind.None)]
    [InlineData("System.Data.DataTable", "{System.Data.DataTable}", true, DebugVisualiserKind.None)]
    [InlineData("int?", "3", true, DebugVisualiserKind.None)]
    [InlineData(null, "Expand to load", true, DebugVisualiserKind.None)]
    [InlineData(null, "\"looks like a string\"", false, DebugVisualiserKind.None)]
    public void RowsAreOfferedTheVisualiserThatFitsThem(string? type, string value, bool hasChildren, DebugVisualiserKind kind) =>
        Assert.Equal(kind, DebugVisualiserClassifier.Classify(type, value, hasChildren));
}
