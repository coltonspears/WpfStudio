using System.Text.Json.Nodes;
using WpfStudio.Extensions.Grammars;
using WpfStudio.Extensions.Grammars.Coloring;
using WpfStudio.Extensions.Grammars.Reading;

namespace WpfStudio.Extensions.Tests.Grammars;

/// <summary>
/// How grammars name the parts of lines.
/// </summary>
public sealed class TokenizerTests
{
    [Fact]
    public void Words() => AssertNames(
        """{ "scopeName": "s", "patterns": [{ "match": "\\b(let) +(\\w+)", "captures": { "1": { "name": "keyword" }, "2": { "name": "variable.$2" } } }, { "match": "\\d+", "name": "number" }] }""",
        "let one = 15;",
        "let: s keyword | ' ': s | one: s variable.one | ' = ': s | 15: s number | ;: s");

    [Fact]
    public void BlocksOverSeveralLines() => AssertNames(
        """
        { "scopeName": "s", "patterns": [{ "begin": "/\\*", "end": "\\*/", "name": "comment", "contentName": "text", "captures": { "0": { "name": "mark" } }, "patterns": [{ "match": "TODO", "name": "task" }] }] }
        """,
        "a /* b\nTODO\nc */ d",
        "'a ': s | /*: s comment mark | ' b': s comment text\nTODO: s comment text task\n'c ': s comment text | */: s comment mark | ' d': s");

    [Fact]
    public void EndsThatDependOnTheBegin() => AssertNames(
        """{ "scopeName": "s", "patterns": [{ "begin": "r(#*)\"", "end": "\"\\1", "name": "string" }] }""",
        "r#\"a\"b\"# c",
        "r#\"a\"b\"#: s string | ' c': s");

    [Fact]
    public void RulesWithinGroups() => AssertNames(
        """
        { "scopeName": "s", "patterns": [{ "match": "<([^>]*)>(.)", "name": "tag", "captures": { "1": { "name": "inner", "patterns": [{ "match": "\\w+", "name": "word" }] }, "2": { "name": "after" } } }] }
        """,
        "<a =b>c",
        "<: s tag | a: s tag inner word | ' =': s tag inner | b: s tag inner word | >: s tag | c: s tag after");

    [Fact]
    public void GroupsWithinGroups() => AssertNames(
        """{ "scopeName": "s", "patterns": [{ "match": "((a)b)c", "captures": { "0": { "name": "all" }, "1": { "name": "outer" }, "2": { "name": "inner" } } }] }""",
        "abc",
        "a: s all outer inner | b: s all outer | c: s all");

    [Fact]
    public void RulesThatReferToEachOther() => AssertNames(
        """
        { "scopeName": "s", "patterns": [{ "include": "#expression" }], "repository": {
          "expression": { "patterns": [{ "include": "#list" }, { "match": "\\w", "name": "word" }] },
          "list": { "begin": "\\(", "end": "\\)", "name": "list", "patterns": [{ "include": "$self" }] } } }
        """,
        "(a(b))c",
        "(: s list | a: s list word | (: s list list | b: s list list word | )): s list list | c: s word".Replace(")): s list list", "): s list list | ): s list", StringComparison.Ordinal));

    [Fact]
    public void OtherGrammars()
    {
        var inner = Read("""{ "scopeName": "inner", "patterns": [{ "include": "$base" }, { "match": "x", "name": "x" }], "repository": { "only": { "match": "y", "name": "y" } } }""");
        var outer = Read("""{ "scopeName": "outer", "patterns": [{ "match": "z", "name": "z" }, { "begin": "\\[", "end": "\\]", "patterns": [{ "include": "inner" }] }, { "include": "inner#only" }, { "include": "missing" }] }""");

        Assert.Equal("[: outer | x: outer x | z: outer z | y: outer y | ]: outer | y: outer y", Write("[xzy]y", new GrammarTokenizer(outer, scope => scope == "inner" ? inner : null)));
    }

    [Fact]
    public void LinesThatGoOn() => AssertNames(
        """{ "scopeName": "s", "patterns": [{ "begin": "^> ", "while": "^(>) ", "name": "quote", "whileCaptures": { "1": { "name": "mark" } }, "patterns": [{ "begin": "\\*", "end": "\\*", "name": "bold" }] }] }""",
        "> a *b\n> c\nd*",
        "'> a ': s quote | *b: s quote bold\n>: s quote mark | ' ': s quote | c: s quote bold\nd*: s");

    [Fact]
    public void PlacesRightAfterABegin() => AssertNames(
        """{ "scopeName": "s", "patterns": [{ "begin": "a", "end": "$", "patterns": [{ "match": "\\Gb", "name": "first" }, { "match": "b", "name": "other" }] }] }""",
        "abb",
        "a: s | b: s first | b: s other");

    [Fact]
    public void RulesBeforeTheEnd() => AssertNames(
        """{ "scopeName": "s", "patterns": [{ "begin": "'", "end": "'", "applyEndPatternLast": 1, "name": "string", "patterns": [{ "match": "''", "name": "escape" }] }] }""",
        "'a''b' c",
        "'a: s string | '': s string escape | b': s string | ' c': s");

    [Theory]
    [InlineData("""{ "scopeName": "s", "patterns": [{ "match": "(?=a)", "name": "n" }] }""")]
    [InlineData("""{ "scopeName": "s", "patterns": [{ "begin": "(?=a)", "end": "(?=a)", "name": "n" }] }""")]
    [InlineData("""{ "scopeName": "s", "patterns": [{ "begin": "(?=a)", "end": "b", "patterns": [{ "include": "$self" }] }] }""")]
    public void RulesThatTakeNothingDoNotGoOnForever(string grammar) => Assert.Equal("aa".Length, Names(grammar, "aa").Sum(span => span.Length));

    [Fact]
    public void ReadsPropertyLists()
    {
        var file = PropertyList.Read("""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple Computer//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0"><dict>
              <key>name</key><string>Sample</string>
              <key>scopeName</key><string>source.sample</string>
              <key>fileTypes</key><array><string>smp</string></array>
              <key>patterns</key><array><dict><key>match</key><string>&lt;a&gt;</string><key>name</key><string>tag</string></dict></array>
            </dict></plist>
            """);
        var grammar = GrammarReader.Read(Assert.IsType<JsonObject>(file));

        Assert.NotNull(grammar);
        Assert.Equal(("Sample", "source.sample"), (grammar.Name, grammar.Scope));
        Assert.Equal(["smp"], grammar.FileTypes);
        Assert.Equal("<a>: source.sample tag", Write("<a>", new GrammarTokenizer(grammar, _ => null)));
    }

    [Fact]
    public void KnowsWhenNothingHasChanged()
    {
        const string Text = """{ "scopeName": "s", "patterns": [{ "begin": "(\")", "end": "\\1", "name": "string" }] }""";
        var tokenizer = new GrammarTokenizer(Read(Text), _ => null);

        Assert.Equal(tokenizer.Read("a \"b", null).End, tokenizer.Read("\"", null).End);
        Assert.NotEqual(tokenizer.Read("a", null).End, tokenizer.Read("\"", null).End);
    }

    private static void AssertNames(string grammar, string text, string names) => Assert.Equal(names, Write(text, new GrammarTokenizer(Read(grammar), _ => null)));

    private static IReadOnlyList<ScopeSpan> Names(string grammar, string line) => new GrammarTokenizer(Read(grammar), _ => null).Read(line, null).Spans;

    private static Grammar Read(string text) => GrammarReader.Read(Assert.IsType<JsonObject>(JsonNode.Parse(text))) ?? throw new InvalidOperationException("It isn't a grammar.");

    private static string Write(string text, GrammarTokenizer tokenizer)
    {
        LineState? state = null;
        var lines = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            var read = tokenizer.Read(line, state);
            lines.Add(string.Join(" | ", read.Spans.Select(span => $"{Quote(line.Substring(span.Start, span.Length))}: {span.Scopes}")));
            state = read.End;
        }

        return string.Join('\n', lines);
    }

    private static string Quote(string text) => text.Trim() == text ? text : $"'{text}'";
}
