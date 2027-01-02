using System.Text.Json.Nodes;
using WpfStudio.Extensions.Grammars.Typing;

namespace WpfStudio.Extensions.Tests.Grammars;

/// <summary>
/// How languages are typed by their rules. The caret is the bar in each text.
/// </summary>
public sealed class TypingTests
{
    private const string Configuration = """
        {
          // Comments are allowed.
          "comments": { "lineComment": "//", "blockComment": ["/*", "*/"] },
          "brackets": [["{", "}"], ["(", ")"]],
          "autoClosingPairs": [{ "open": "{", "close": "}" }, ["(", ")"], { "open": "\"", "close": "\"", "notIn": ["string"] }, { "open": "/**", "close": " */", "notIn": ["string"] }],
          "surroundingPairs": [["(", ")"], ["\"", "\""]],
          "indentationRules": { "increaseIndentPattern": "^\\s*if\\b.*:$", "decreaseIndentPattern": "^\\s*(else|\\})" },
          "onEnterRules": [
            { "beforeText": "^\\s*/\\*\\*(?!/)([^*]|\\*(?!/))*$", "afterText": "^\\s*\\*/$", "action": { "indent": "indentOutdent", "appendText": " * " } },
            { "beforeText": { "pattern": "^\\s*RETURN\\b", "flags": "i" }, "action": { "indent": "outdent" } },
            { "beforeText": "^ \\*/$", "action": { "indent": "none", "removeText": 1 } }
          ],
        }
        """;

    private static readonly LanguageRules s_rules = Read(Configuration);

    [Theory]
    [InlineData("f|", "(", "f(|)")]
    [InlineData("f|a", "(", null)]
    [InlineData("f|;", "(", "f(|);")]
    [InlineData("f(a|)", ")", "f(a)|")]
    [InlineData("a = |", "\"", "a = \"|\"")]
    [InlineData("don|", "\"", null)]
    [InlineData("\"\\|\"", "\"", null)]
    [InlineData("/*|", "*", "/**| */")]
    [InlineData("a|", "b", null)]
    [InlineData("  a\n  els|", "e", "  a\nelse|")]
    [InlineData("    a\nels|", "e", null)]
    public void Pairs(string text, string input, string? typed) => Assert.Equal(typed, Apply(text, place => PairTyping.Type(s_rules, place, input)));

    [Fact]
    public void NoPairsWithinStrings() => Assert.Null(Apply("|", place => PairTyping.Type(s_rules, place with { Within = "string" }, "\"")));

    [Fact]
    public void AroundTheSelection()
    {
        Assert.Equal(new TypingEdit(2, 3, "(one)", 7), PairTyping.Surround(s_rules, "a one", 2, 3, "("));
        Assert.Null(PairTyping.Surround(s_rules, "a one", 2, 3, "{"));
    }

    [Theory]
    [InlineData("f(|)", "f|")]
    [InlineData("\"|\"", "|")]
    [InlineData("f(a|)", null)]
    public void Backspace(string text, string? typed) => Assert.Equal(typed, Apply(text, place => PairTyping.Backspace(s_rules, place)));

    [Theory]
    [InlineData("  {|}", "  {\n    |\n  }")]
    [InlineData("  {|", "  {\n    |")]
    [InlineData("  a|", null)]
    [InlineData("if a:|", "if a:\n  |")]
    [InlineData("  return 1|", "  return 1\n|")]
    [InlineData("/** | */", "/** \n   * |\n */")]
    [InlineData(" */|", " */\n|")]
    public void Enter(string text, string? typed) => Assert.Equal(typed, Apply(text, place => EnterTyping.Enter(s_rules, place)));

    [Fact]
    public void Comments()
    {
        Assert.Equal("//", s_rules.LineComment);
        Assert.Equal(new TextPair("/*", "*/").Open, s_rules.BlockComment?.Open);
        Assert.Equal("#", Read("""{ "comments": { "lineComment": { "comment": "#", "noIndent": true } } }""").LineComment);
        Assert.Null(Read("{}").LineComment);
    }

    private static LanguageRules Read(string text)
    {
        var file = JsonNode.Parse(text, documentOptions: new System.Text.Json.JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = System.Text.Json.JsonCommentHandling.Skip
        });

        return LanguageRulesReader.Read(Assert.IsType<JsonObject>(file));
    }

    private static string? Apply(string text, Func<TypingPlace, TypingEdit?> type)
    {
        var caret = text.IndexOf('|', StringComparison.Ordinal);
        var plain = text.Remove(caret, 1);

        return type(new TypingPlace(plain, caret, "  ", "\n")) is { } edit
            ? plain
                .Remove(edit.Start, edit.Length)
                .Insert(edit.Start, edit.Text)
                .Insert(edit.Caret, "|")
            : null;
    }
}
