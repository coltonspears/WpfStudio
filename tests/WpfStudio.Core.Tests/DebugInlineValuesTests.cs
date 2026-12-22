using System.Text;
using WpfStudio.Core.Debugging.DebugInline;

namespace WpfStudio.Core.Tests;

/// <summary>The values the editor shows at the end of lines while the debugger is stopped.</summary>
public sealed class DebugInlineValuesTests
{
    // Body lines start on line 5; the signature is line 3.
    private const int BodyLine = 5;

    private static DebugInlineVariable V(string name, string value) => new(name, value);

    private static string Lines(params string[] lines) => string.Join("\n", lines);

    /// <summary>A method <c>M(int a, string b)</c> in a class, with <paramref name="body"/> starting on line 5.</summary>
    private static string InMethod(params string[] body) =>
        Lines(["class C", "{", "    void M(int a, string b)", "    {", .. body.Select(line => "        " + line), "    }", "}"]);

    /// <summary>The note texts by line for a stop on the last body line (or <paramref name="stop"/>).</summary>
    private static Dictionary<int, string> Notes(string[] body, DebugInlineVariable[] locals, DebugInlineVariable[]? members = null, int stop = 0) =>
        Notes(InMethod(body), stop > 0 ? stop : BodyLine + body.Length - 1, locals, members);

    private static Dictionary<int, string> Notes(string text, int stop, DebugInlineVariable[] locals, DebugInlineVariable[]? members = null, IReadOnlyDictionary<string, string>? previous = null) =>
        DebugInlineValues.Compute(text, stop, locals, members, previous).Lines.ToDictionary(pair => pair.Key, pair => pair.Value.Text);

    /// <summary>The one body line's note, or null.</summary>
    private static string? Note(string line, params DebugInlineVariable[] locals) => Notes([line], locals).GetValueOrDefault(BodyLine);

    // ------------------------------------------------------------------ Names found, in order, once

    [Fact]
    public void NamesAreShownInTheOrderTheLineUsesThem() =>
        Assert.Equal("sum = 3, a = 1, count = 2", Note("var sum = a + count;", V("a", "1"), V("count", "2"), V("sum", "3")));

    [Fact]
    public void ANameUsedTwiceIsShownOnce() => Assert.Equal("x = 1", Note("x = x + x;", V("x", "1")));

    [Fact]
    public void NamesThatAreNotVariablesOfTheFrameShowNothing() => Assert.Null(Note("Console.WriteLine(Total);", V("x", "1")));

    [Fact]
    public void KeywordsAreNotVariablesEvenWhenTheDebuggerListsThem() =>
        Assert.Equal("x = 1", Note("this.Run(x);", V("this", "{C}"), V("x", "1")));

    [Fact]
    public void AnEmptyVariableListGivesNoNotes() => Assert.Empty(Notes(InMethod("var x = a;"), BodyLine, []).Keys);

    [Fact]
    public void AStopOutsideTheTextGivesNoNotes()
    {
        Assert.Same(DebugInlineNotes.Empty, DebugInlineValues.Compute(InMethod("x++;"), 0, [V("x", "1")]));
        Assert.Same(DebugInlineNotes.Empty, DebugInlineValues.Compute("", 1, [V("x", "1")]));
    }

    [Fact]
    public void AVerbatimIdentifierIsTheVariableOfThatName() => Assert.Equal("class = 2", Note("Use(@class);", V("class", "2")));

    // ------------------------------------------------------------------ Strings, characters, comments, directives

    [Fact]
    public void TheTextOfARegularStringIsSkipped() => Assert.Equal("y = 2", Note("Log(\"x is \" + y);", V("x", "1"), V("y", "2")));

    [Fact]
    public void AnEscapedQuoteDoesNotEndAString() => Assert.Equal("y = 2", Note("Log(\"say \\\"x\\\" \" + y);", V("x", "1"), V("y", "2")));

    [Fact]
    public void AVerbatimStringEndsAtAQuoteAfterABackslash() =>
        Assert.Equal("y = 2", Note("Log(@\"x \"\"x\"\" \\\" + y);", V("x", "1"), V("y", "2")));

    [Fact]
    public void AVerbatimStringOverSeveralLinesKeepsTheLinesCounted()
    {
        var notes = Notes(["var s = @\"x", "x\" + y;", "Use(x);"], [V("x", "1"), V("y", "2"), V("s", "\"\"")]);
        Assert.Equal("s = \"\"", notes[BodyLine]);
        Assert.Equal("y = 2", notes[BodyLine + 1]);
        Assert.Equal("x = 1", notes[BodyLine + 2]);
    }

    [Fact]
    public void TheHoleOfAnInterpolatedStringIsCode() => Assert.Equal("x = 1", Note("Log($\"x is {x} and y\");", V("x", "1"), V("y", "2")));

    [Fact]
    public void DoubledBracesInAnInterpolatedStringAreText() => Assert.Equal("y = 2", Note("Log($\"{{x}} {y}\");", V("x", "1"), V("y", "2")));

    [Fact]
    public void AFormatClauseIsText() => Assert.Equal("x = 1", Note("Log($\"{x:y} {x,5}\");", V("x", "1"), V("y", "2")));

    [Fact]
    public void VerbatimInterpolatedStringsInBothOrdersHaveHoles() =>
        Assert.Equal("x = 1, y = 2", Note("Log($@\"\\{x}\" + @$\"z{y}z\");", V("x", "1"), V("y", "2"), V("z", "3")));

    [Fact]
    public void ARawStringIsSkipped() => Assert.Equal("y = 2", Note("Log(\"\"\"x \"quoted\" x\"\"\" + y);", V("x", "1"), V("y", "2")));

    [Fact]
    public void ARawStringOverSeveralLinesIsSkipped()
    {
        var notes = Notes(["var s = \"\"\"", "    x", "    \"\"\";", "Use(x);"], [V("x", "1"), V("s", "\"x\"")]);
        Assert.Equal(["s = \"x\"", "x = 1"], notes.OrderBy(pair => pair.Key).Select(pair => pair.Value));
        Assert.Equal(BodyLine + 3, notes.Keys.Max());
    }

    [Fact]
    public void ARawInterpolatedStringHasHoles() => Assert.Equal("x = 1", Note("Log($\"\"\"{x} y\"\"\");", V("x", "1"), V("y", "2")));

    [Fact]
    public void ARawStringWithTwoDollarsOpensHolesWithTwoBraces() =>
        Assert.Equal("y = 2", Note("Log($$\"\"\"{x} {{y}}\"\"\");", V("x", "1"), V("y", "2")));

    [Fact]
    public void AStringInsideAHoleIsSkippedAndItsHolesRead() =>
        Assert.Equal("flag = true, y = 2, z = 3", Note("Log($\"{(flag ? \"x\" : $\"{y}\")} {z}\");", V("flag", "true"), V("x", "1"), V("y", "2"), V("z", "3")));

    [Fact]
    public void CharacterLiteralsAreSkipped() => Assert.Equal("c = 1", Note("c = 'x' + '\\'' + 'y';", V("c", "1"), V("x", "2"), V("y", "3")));

    [Fact]
    public void ALineCommentIsSkipped() => Assert.Equal("y = 2", Note("y = 1; // then x", V("x", "1"), V("y", "2")));

    [Fact]
    public void ABlockCommentOverSeveralLinesIsSkipped()
    {
        var notes = Notes(["/* x", "   x */ y++;"], [V("x", "1"), V("y", "2")]);
        Assert.Equal(new Dictionary<int, string> { [BodyLine + 1] = "y = 2" }, notes);
    }

    [Fact]
    public void APreprocessorLineIsSkipped()
    {
        var notes = Notes(["#if x", "y++;", "#endif"], [V("x", "1"), V("y", "2")], stop: BodyLine + 1);
        Assert.Equal(new Dictionary<int, string> { [BodyLine + 1] = "y = 2" }, notes);
    }

    [Fact]
    public void AUtf8StringSuffixIsNotAName() => Assert.Equal("y = 2", Note("Write(\"a\"u8, y);", V("u8", "1"), V("y", "2")));

    // ------------------------------------------------------------------ Member access, labels, initializers

    [Fact]
    public void AMemberOfAnotherObjectIsNotTheVariable() =>
        Assert.Equal("order = {Order}, x = 1", Note("order.x = x;", V("order", "{Order}"), V("x", "1")));

    [Fact]
    public void AConditionalMemberAccessIsNotTheVariable() => Assert.Equal("order = null", Note("Use(order?.x);", V("order", "null"), V("x", "1")));

    [Fact]
    public void ANamedArgumentsLabelIsNotTheVariable()
    {
        Assert.Equal("y = 2", Note("Save(x: y);", V("x", "1"), V("y", "2")));
        Assert.Equal("y = 2", Note("Save(1, x: y);", V("x", "1"), V("y", "2")));
    }

    [Fact]
    public void BothBranchesOfAConditionalAreVariables() =>
        Assert.Equal("r = 0, c = true, x = 1, y = 2", Note("var r = c ? x : y;", V("c", "true"), V("r", "0"), V("x", "1"), V("y", "2")));

    [Fact]
    public void APropertyPatternsMemberIsNotTheVariable() => Assert.Equal("o = {O}", Note("if (o is { x: 3 }) return;", V("o", "{O}"), V("x", "1")));

    [Fact]
    public void AMemberAnObjectInitializerSetsIsNotTheVariable() =>
        Assert.Equal("o = {Order}, x = 1", Note("var o = new Order { x = x, Total = 2 };", V("o", "{Order}"), V("x", "1")));

    [Fact]
    public void InitializersAfterArgumentsAndTargetTypedNewAreRecognized()
    {
        Assert.Equal("o = {Order}, y = 2", Note("var o = new Order(1) { x = y };", V("o", "{Order}"), V("x", "1"), V("y", "2")));
        Assert.Equal("o = {Order}, y = 2", Note("Order o = new() { x = y };", V("o", "{Order}"), V("x", "1"), V("y", "2")));
        Assert.Equal("o = {Order}, y = 2", Note("var o = new Dictionary<string, int> { x = y };", V("o", "{Order}"), V("x", "1"), V("y", "2")));
    }

    [Fact]
    public void AMemberAWithExpressionSetsIsNotTheVariable() =>
        Assert.Equal("q = {P}, p = {P}, y = 2", Note("var q = p with { x = y };", V("p", "{P}"), V("q", "{P}"), V("x", "1"), V("y", "2")));

    [Fact]
    public void AnAssignmentAtTheStartOfABlockIsAVariable()
    {
        Assert.Equal("a = true, x = 1", Note("if (a) { x = 2; }", V("a", "true"), V("x", "1")));
        Assert.Equal("x = 1", Note("Run(() => { x = 1; });", V("x", "1")));
        Assert.Equal("x = 1", Note("if (new Order().Ok) { x = 1; }", V("x", "1")));
    }

    [Fact]
    public void ANameQualifiedByAnAliasIsNotTheVariable() => Assert.Null(Note("global::x.Run();", V("x", "1")));

    // ------------------------------------------------------------------ Members of this

    [Fact]
    public void ThisDotNameIsAMemberOfThis() =>
        Assert.Equal("count = 5, n = 1", Notes(["this.count = n;"], [V("n", "1")], [V("count", "5")])[BodyLine]);

    [Fact]
    public void ABareNameThatIsNotALocalIsAMemberOfThis() =>
        Assert.Equal("total = 7, n = 1", Notes(["total += n;"], [V("n", "1")], [V("total", "7")])[BodyLine]);

    [Fact]
    public void ALocalHidesAMemberOfTheSameNameAndThisDotNameStillReachesIt() =>
        Assert.Equal("this.x = 9, x = 1", Notes(["this.x = x;"], [V("x", "1")], [V("x", "9")])[BodyLine]);

    [Fact]
    public void WithoutMembersThisDotNameShowsNothing() => Assert.Null(Note("this.count = 1;", V("n", "1")));

    [Fact]
    public void OnlyTheFirstMemberOfAChainAfterThisIsAMemberOfThis() =>
        Assert.Equal("order = {Order}", Notes(["Use(this.order.total);"], [], [V("order", "{Order}"), V("total", "3")])[BodyLine]);

    [Fact]
    public void MembersAloneAreEnoughToShowNotes() =>
        Assert.Equal("total = 7", Notes(["total++;"], [], [V("total", "7")])[BodyLine]);

    // ------------------------------------------------------------------ Limits and shortening

    [Fact]
    public void ALineShowsAtMostFourValuesThenAnEllipsis()
    {
        var notes = DebugInlineValues.Compute(InMethod("Use(p, q, r, s, t, u);"), BodyLine, [V("p", "1"), V("q", "2"), V("r", "3"), V("s", "4"), V("t", "5"), V("u", "6")]);
        var note = notes.At(BodyLine)!;
        Assert.Equal(DebugInlineValues.MaxValuesPerLine, note.Values.Count);
        Assert.True(note.More);
        Assert.Equal("p = 1, q = 2, r = 3, s = 4, …", note.Text);
    }

    [Fact]
    public void FourValuesExactlyHaveNoEllipsis()
    {
        var note = DebugInlineValues.Compute(InMethod("Use(p, q, r, s);"), BodyLine, [V("p", "1"), V("q", "2"), V("r", "3"), V("s", "4")]).At(BodyLine)!;
        Assert.False(note.More);
        Assert.Equal("p = 1, q = 2, r = 3, s = 4", note.Text);
    }

    [Fact]
    public void AShortValueIsKept() => Assert.Equal("42", DebugInlineValues.Shorten("42"));

    [Fact]
    public void ALongValueIsCutWithAnEllipsis()
    {
        var shortened = DebugInlineValues.Shorten(new string('a', 100));
        Assert.Equal(DebugInlineValues.MaxValueLength, shortened.Length);
        Assert.EndsWith("a…", shortened, StringComparison.Ordinal);
        Assert.Equal(new string('a', 60), DebugInlineValues.Shorten(new string('a', 60)));
    }

    [Fact]
    public void ALongStringKeepsItsQuotes()
    {
        var shortened = DebugInlineValues.Shorten("\"" + new string('b', 100) + "\"");
        Assert.Equal(DebugInlineValues.MaxValueLength, shortened.Length);
        Assert.StartsWith("\"bbb", shortened, StringComparison.Ordinal);
        Assert.EndsWith("b…\"", shortened, StringComparison.Ordinal);
    }

    [Fact]
    public void LineBreaksAndTabsBecomeSpaces() => Assert.Equal("one two three four", DebugInlineValues.Shorten("one\r\ntwo\nthree\tfour"));

    [Fact]
    public void ACutDoesNotSplitASurrogatePair()
    {
        var value = new string('a', 58) + "😀" + new string('a', 20);
        var shortened = DebugInlineValues.Shorten(value);
        Assert.False(char.IsHighSurrogate(shortened[^2]));
        Assert.EndsWith("…", shortened, StringComparison.Ordinal);
    }

    [Fact]
    public void NotesShowShortenedValues() =>
        Assert.Equal("s = \"" + new string('x', 57) + "…\"", Note("Use(s);", V("s", "\"" + new string('x', 200) + "\"")));

    // ------------------------------------------------------------------ Changed values

    [Fact]
    public void AValueThatChangedSinceThePreviousStopIsMarked()
    {
        var text = InMethod("Use(x, y, z);");
        var first = new[] { V("x", "1"), V("y", "2") };
        var history = new DebugInlineHistory();
        var frame = DebugInlineValues.FrameKey(@"C:\src\C.cs", "C.M");
        Assert.Null(history.Compare(frame, 1, DebugInlineValues.Snapshot(first)));
        Assert.All(DebugInlineValues.Compute(text, BodyLine, first).At(BodyLine)!.Values, value => Assert.False(value.Changed));

        var second = new[] { V("x", "1"), V("y", "3"), V("z", "4") };
        var previous = history.Compare(frame, 2, DebugInlineValues.Snapshot(second));
        var values = DebugInlineValues.Compute(text, BodyLine, second, previous: previous).At(BodyLine)!.Values;
        Assert.Equal([("x", false), ("y", true), ("z", false)], values.Select(value => (value.Label, value.Changed)));
    }

    [Fact]
    public void AChangedMemberOfThisIsMarked()
    {
        var history = new DebugInlineHistory();
        history.Compare("f", 1, DebugInlineValues.Snapshot([], [V("total", "1")]));
        var previous = history.Compare("f", 2, DebugInlineValues.Snapshot([], [V("total", "2")]));
        var value = Assert.Single(DebugInlineValues.Compute(InMethod("total++;"), BodyLine, [], [V("total", "2")], previous).At(BodyLine)!.Values);
        Assert.True(value.Changed);
    }

    [Fact]
    public void ReadingAFrameAgainAtTheSameStopKeepsItsMarks()
    {
        var history = new DebugInlineHistory();
        history.Compare("f", 1, new Dictionary<string, string> { ["x"] = "1" });
        var before = history.Compare("f", 2, new Dictionary<string, string> { ["x"] = "2" });
        Assert.Equal("1", before!["x"]);
        // Another frame is chosen, then this one again: the same stop compares with the same values.
        history.Compare("g", 2, new Dictionary<string, string>());
        Assert.Equal("1", history.Compare("f", 2, new Dictionary<string, string> { ["x"] = "2" })!["x"]);
    }

    [Fact]
    public void AnUnknownFrameOrALateAnswerFromAnOlderStopHasNothingToCompare()
    {
        var history = new DebugInlineHistory();
        Assert.Null(history.Compare("f", 5, new Dictionary<string, string>()));
        Assert.Null(history.Compare("f", 4, new Dictionary<string, string>()));
        history.Clear();
        Assert.Equal(0, history.Count);
    }

    [Fact]
    public void TheHistoryStartsAgainPastItsLimit()
    {
        var history = new DebugInlineHistory();
        for (int frame = 0; frame <= DebugInlineHistory.MaxFrames; frame++) history.Compare("f" + frame, 1, new Dictionary<string, string>());
        Assert.Equal(1, history.Count);
    }

    [Fact]
    public void FramesAreTheSameWhateverTheCaseOfTheirPath()
    {
        Assert.Equal(DebugInlineValues.FrameKey(@"C:\Src\A.cs", "A.M"), DebugInlineValues.FrameKey(@"c:\src\a.cs", "A.M"));
        Assert.NotEqual(DebugInlineValues.FrameKey(@"C:\Src\A.cs", "A.M"), DebugInlineValues.FrameKey(@"C:\Src\A.cs", "A.N"));
    }

    [Fact]
    public void ASnapshotKeysMembersApartFromLocals() =>
        Assert.Equal(new Dictionary<string, string> { ["x"] = "1", ["this.x"] = "2" }, DebugInlineValues.Snapshot([V("x", "1"), V("x", "outer")], [V("x", "2")]));

    // ------------------------------------------------------------------ The lines annotated

    [Fact]
    public void LinesBelowTheStopAndOutsideTheMethodShowNothing()
    {
        var text = Lines("class C", "{", "    int x = 1;", "    void M(int a)", "    {", "        x = a;", "        x = a + 1;", "        x = a + 2;", "    }", "}");
        var notes = Notes(text, 7, [V("a", "1"), V("x", "2")]);
        Assert.Equal([4, 6, 7], notes.Keys.Order());
        Assert.Equal("a = 1", notes[4]);
        Assert.Equal((4, 7), DebugInlineValues.RangeFor(text, 7));
    }

    [Fact]
    public void TheParametersShowOnTheSignatureLine() =>
        Assert.Equal("a = 1, b = \"z\"", Notes(["Use(a);"], [V("a", "1"), V("b", "\"z\"")])[3]);

    [Fact]
    public void ASignatureOverSeveralLinesStartsTheRange()
    {
        var text = Lines("class C", "{", "    void M(", "        int a,", "        int b)", "    {", "        Use(a);", "    }", "}");
        Assert.Equal((3, 7), DebugInlineValues.RangeFor(text, 7));
        Assert.Equal("b = 2", Notes(text, 7, [V("a", "1"), V("b", "2")])[5]);
    }

    [Fact]
    public void ALambdaOrLocalFunctionBelongsToItsMethod()
    {
        var text = InMethod("Run(() =>", "{", "    Use(a);", "});");
        Assert.Equal((3, BodyLine + 2), DebugInlineValues.RangeFor(text, BodyLine + 2));
    }

    [Fact]
    public void ARegionAroundMembersIsNotTheMember()
    {
        var text = Lines("class C", "{", "    #region Work", "    void M(int a)", "    {", "        Use(a);", "    }", "    #endregion", "}");
        Assert.Equal((4, 6), DebugInlineValues.RangeFor(text, 6));
    }

    [Fact]
    public void AMethodWithAClassConstraintIsAMemberAndARecordIsAType()
    {
        var text = Lines("namespace N", "{", "    record R(int A)", "    {", "        void M<T>(T a) where T : class", "        {", "            Use(a);", "        }", "    }", "}");
        Assert.Equal((5, 7), DebugInlineValues.RangeFor(text, 7));
    }

    [Fact]
    public void AnExpressionBodiedMemberAnnotatesOnlyTheStoppedLine()
    {
        var text = Lines("class C", "{", "    int M(int a) =>", "        a + 1;", "}");
        Assert.Equal((4, 4), DebugInlineValues.RangeFor(text, 4));
    }

    [Fact]
    public void TopLevelStatementsAreReadFromTheTopOfTheFile()
    {
        var text = Lines("var a = 1;", "var b = a + 1;", "Console.WriteLine(b);");
        Assert.Equal((1, 3), DebugInlineValues.RangeFor(text, 3));
        Assert.Equal("a = 1", Notes(text, 3, [V("a", "1"), V("b", "2")])[1]);
    }

    [Fact]
    public void ALongMemberIsReadAtMostFourHundredLinesUp()
    {
        var body = Enumerable.Range(0, 1000).Select(_ => "x++;").ToArray();
        var text = InMethod(body);
        int stop = BodyLine + 999;
        Assert.Equal((stop - DebugInlineValues.MaxLines + 1, stop), DebugInlineValues.RangeFor(text, stop));
        Assert.Equal(DebugInlineValues.MaxLines, DebugInlineValues.Compute(text, stop, [V("x", "1")]).Count);
    }

    [Fact]
    public void AFileOfFiveThousandLinesIsReadInWorkThatGrowsWithTheMemberNotTheFile()
    {
        var text = new StringBuilder("class C\n{\n");
        for (int method = 0; method < 500; method++)
        {
            text.Append("    void M").Append(method).Append("(int a)\n    {\n");
            for (int line = 0; line < 6; line++) text.Append("        var s = $\"{a} and \\\"quoted\\\" {(a > 1 ? \"x\" : a)}\"; // a\n");
            text.Append("    }\n\n");
        }
        text.Append("}\n");
        var source = text.ToString();
        Assert.True(source.Split('\n').Length > 5000);
        int stop = source.Split('\n').Length - 4;
        var notes = DebugInlineValues.Compute(source, stop, [V("a", "1"), V("s", "\"\"")]);
        Assert.Equal(7, notes.Count); // The signature and six lines.
        int memberLength = Enumerable.Range(notes.FirstLine, notes.LastLine - notes.FirstLine + 1).Sum(line => source.Split('\n')[line - 1].Length + 1);
        Assert.InRange(notes.Steps, 1, memberLength * 2);
    }

    [Fact]
    public void TheScannerLooksAtEachCharacterAboutOnce()
    {
        var line = "var s = $\"{a} {{b}} {c:N2}\" + @\"d\"\"e\" + \"\"\"f\"\"\" + 'g'; /* h */ // i\n";
        var text = string.Concat(Enumerable.Repeat(line, 2000));
        var scanner = DebugInlineScanner.Scan(text, 0, text.Length, 1);
        Assert.InRange(scanner.Steps, text.Length / 2, text.Length * 2);
        Assert.Equal(2001, scanner.Tokens[^1].Line + 1);
    }

    [Fact]
    public void TheScannerReadsHolesAndSkipsEverythingElse()
    {
        var text = "a $\"{b} {{c}}\" @\"d\" 'e' // f\n#if g\n/* h */ i";
        var names = DebugInlineScanner.Scan(text, 0, text.Length, 1).Tokens.Where(token => token.Kind == DebugInlineTokenKind.Identifier).Select(token => (token.Text, token.Line));
        Assert.Equal([("a", 1), ("b", 1), ("i", 3)], names);
    }

    // ------------------------------------------------------------------ The saved toggle

    [Fact]
    public async Task TheToggleIsOnUnlessSavedOffAndSurvivesABrokenFile()
    {
        var directory = Directory.CreateTempSubdirectory("WpfStudio-DebugInline-");
        try
        {
            var path = Path.Combine(directory.FullName, DebugInlineSettings.FileName);
            Assert.True((await DebugInlineSettings.LoadAsync(path)).ShowValues);
            await new DebugInlineSettings { ShowValues = false }.SaveAsync(path);
            Assert.False((await DebugInlineSettings.LoadAsync(path)).ShowValues);
            await File.WriteAllTextAsync(path, "{ not json");
            Assert.True((await DebugInlineSettings.LoadAsync(path)).ShowValues);
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
