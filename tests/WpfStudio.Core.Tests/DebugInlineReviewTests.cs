using WpfStudio.Core.Debugging.DebugInline;

namespace WpfStudio.Core.Tests;

/// <summary>
/// Inline values for strings that span lines while their holes hold code, and for values changed while the program is stopped.
/// </summary>
public sealed class DebugInlineReviewTests
{
    private const int BodyLine = 5;

    private static DebugInlineVariable V(string name, string value) => new(name, value);

    private static string InMethod(params string[] body) =>
        string.Join("\n", ["class C", "{", "    void M()", "    {", .. body.Select(line => "        " + line), "    }", "}"]);

    private static readonly DebugInlineVariable[] Locals = [V("a", "1"), V("b", "2"), V("c", "3"), V("s", "\"\"")];

    /// <summary>The notes by line for a stop on the last body line, after checking the scanner gave its tokens in line order.</summary>
    private static Dictionary<int, string> Notes(params string[] body)
    {
        var text = InMethod(body);
        var tokens = DebugInlineScanner.Scan(text, 0, text.Length, 1).Tokens;
        for (int index = 1; index < tokens.Count; index++)
            Assert.True(tokens[index].Line >= tokens[index - 1].Line, $"Token {index} ({tokens[index].Text}) on line {tokens[index].Line} follows one on line {tokens[index - 1].Line}.");
        return DebugInlineValues.Compute(text, BodyLine + body.Length - 1, Locals).Lines.ToDictionary(pair => pair.Key, pair => pair.Value.Text);
    }

    [Fact]
    public void AHoleOnTheClosingLineOfAVerbatimInterpolatedStringKeepsItsValue()
    {
        var notes = Notes("var s = $@\"{a}", "{b}\" + c;");
        Assert.Equal("s = \"\", a = 1", notes[BodyLine]);
        Assert.Equal("b = 2, c = 3", notes[BodyLine + 1]);
    }

    [Fact]
    public void AHoleInARawInterpolatedStringOverSeveralLinesIsOnItsOwnLine()
    {
        var notes = Notes("var s = $\"\"\"", "    {a}", "    \"\"\" + b;");
        Assert.Equal("s = \"\"", notes[BodyLine]);
        Assert.Equal("a = 1", notes[BodyLine + 1]);
        Assert.Equal("b = 2", notes[BodyLine + 2]);
    }

    [Fact]
    public void AnInterpolatedStringNestedInAHoleAcrossLinesKeepsEveryValue()
    {
        var notes = Notes("var s = $@\"{(a > 0 ? $@\"x", "{b}\" : \"\")}\" + c;");
        Assert.Equal("s = \"\", a = 1", notes[BodyLine]);
        Assert.Equal("b = 2, c = 3", notes[BodyLine + 1]);
    }

    [Fact]
    public void AHoleThatSpansLinesPutsEachNameOnItsLine()
    {
        var notes = Notes("var s = $@\"{Add(a,", "b)}\" + c;");
        Assert.Equal("s = \"\", a = 1", notes[BodyLine]);
        Assert.Equal("b = 2, c = 3", notes[BodyLine + 1]);
    }

    [Fact]
    public void CodeAfterAVerbatimStringOverSeveralLinesIsOnTheStringsLastLine()
    {
        var notes = Notes("var s = @\"a", "b\" + c;");
        Assert.Equal("s = \"\"", notes[BodyLine]);
        Assert.Equal("c = 3", notes[BodyLine + 1]);
    }

    [Fact]
    public void AValueAssignedWhileStoppedIsMarkedChangedAndEarlierMarksStay()
    {
        var history = new DebugInlineHistory();
        history.Compare("f", 1, new Dictionary<string, string> { ["x"] = "1", ["y"] = "1" });
        var atStop = history.Compare("f", 2, new Dictionary<string, string> { ["x"] = "1", ["y"] = "2" })!;
        Assert.Equal(("1", "1"), (atStop["x"], atStop["y"]));

        // The user sets x to 5 in the Locals list: read again at the same stop, x is changed, and y still is.
        var assigned = history.Compare("f", 2, new Dictionary<string, string> { ["x"] = "5", ["y"] = "2" })!;
        Assert.NotEqual("5", assigned["x"]);
        Assert.Equal("1", assigned["y"]);

        // The next stop compares with the values as the user left them.
        var next = history.Compare("f", 3, new Dictionary<string, string> { ["x"] = "5", ["y"] = "2" })!;
        Assert.Equal(("5", "2"), (next["x"], next["y"]));
    }

    [Fact]
    public void AValueAssignedAtAFramesFirstStopIsMarkedChanged()
    {
        var history = new DebugInlineHistory();
        Assert.Null(history.Compare("f", 1, new Dictionary<string, string> { ["x"] = "1" }));
        var assigned = history.Compare("f", 1, new Dictionary<string, string> { ["x"] = "2" });
        var value = Assert.Single(DebugInlineValues.Compute(InMethod("Use(x);"), BodyLine, [V("x", "2")], previous: assigned).At(BodyLine)!.Values);
        Assert.True(value.Changed);
    }
}
