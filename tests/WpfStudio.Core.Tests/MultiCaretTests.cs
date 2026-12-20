using System.Text;
using WpfStudio.Core.Text.MultiCaret;

namespace WpfStudio.Core.Tests;

/// <summary>
/// Several carets over plain text. In the marked strings, | is a caret, [ is a selection's anchor and ] its caret, so
/// "[ab]" is "ab" selected left to right and "]ab[" the same selected right to left. Carets are numbered in the order they
/// appear; the first is the primary.
/// </summary>
public sealed class MultiCaretTests
{
    private static readonly MultiCaretTyping Lf = new("\n", 4, ConvertTabsToSpaces: true);
    private static readonly MultiCaretTyping Crlf = new("\r\n", 4, ConvertTabsToSpaces: true);

    private static (MultiCaretString Text, string Plain, MultiCaretSet Set) Parse(string marked)
    {
        var plain = new StringBuilder();
        var ranges = new List<MultiCaretRange>();
        int? anchor = null;
        foreach (char c in marked)
        {
            int at = plain.Length;
            switch (c)
            {
                case '|':
                    ranges.Add(MultiCaretRange.At(at, ranges.Count));
                    break;
                case '[' when anchor is null:
                    anchor = at;
                    break;
                case ']' when anchor is null:
                    anchor = -at - 1;
                    break; // A caret first: the anchor follows.
                case '[':
                    ranges.Add(new(at, -anchor!.Value - 1, ranges.Count));
                    anchor = null;
                    break;
                case ']':
                    ranges.Add(new(anchor!.Value, at, ranges.Count));
                    anchor = null;
                    break;
                default:
                    plain.Append(c);
                    break;
            }
        }
        var text = plain.ToString();
        return (new MultiCaretString(text), text, MultiCaretSet.Create(ranges, 0));
    }

    private static string Render(string text, MultiCaretSet set)
    {
        var marks = new List<(int At, int Rank, char Mark)>();
        foreach (var range in set.Ranges)
        {
            if (range.IsEmpty)
            {
                marks.Add((range.Caret, 1, '|'));
                continue;
            }
            marks.Add((range.Anchor, range.Anchor < range.Caret ? 2 : 0, '['));
            marks.Add((range.Caret, range.Anchor < range.Caret ? 0 : 2, ']'));
        }
        var builder = new StringBuilder(text);
        foreach (var (at, _, mark) in marks.OrderByDescending(mark => mark.At).ThenByDescending(mark => mark.Rank)) builder.Insert(at, mark);
        return builder.ToString();
    }

    private static string Apply(string text, MultiCaretChange change)
    {
        var builder = new StringBuilder(text);
        foreach (var edit in change.Edits.Reverse()) builder.Remove(edit.Offset, edit.Length).Insert(edit.Offset, edit.Text);
        return Render(builder.ToString(), change.After);
    }

    private static string Edit(string marked, Func<MultiCaretString, MultiCaretSet, MultiCaretChange> edit)
    {
        var (text, plain, set) = Parse(marked);
        return Apply(plain, edit(text, set));
    }

    private static string Move(string marked, MultiCaretMove move, bool extend = false, int tabSize = 4)
    {
        var (text, plain, set) = Parse(marked);
        return Render(plain, MultiCaretMotion.Move(text, set, move, extend, tabSize));
    }

    // ------------------------------------------------------------------ the set

    [Theory]
    [InlineData("a||b", "a|b")]                       // carets that meet become one
    [InlineData("a[b|c]d", "a[bc]d")]                 // a caret inside a selection joins it
    [InlineData("a[bc]|d", "a[bc]d")]                 // and so does one at its edge
    [InlineData("|[ab]c", "[ab]c")]
    [InlineData("[ab]c[de]", "[ab]c[de]")]            // selections apart stay apart
    [InlineData("[ab][cd]", "[ab][cd]")]              // selections that only touch stay apart
    [InlineData("|abc|", "|abc|")]                    // carets at 0 and at the end
    public void RangesAreSortedAndMerged(string marked, string expected)
    {
        var (_, plain, set) = Parse(marked);
        Assert.Equal(expected, Render(plain, set));
    }

    [Fact]
    public void OverlappingSelectionsMergeKeepingDirectionAndThePrimary()
    {
        var set = MultiCaretSet.Create([new(5, 1, 3), new(3, 8, 0), new(10, 10, 7)], primaryOrder: 0);
        Assert.Equal(2, set.Count);
        Assert.Equal(new MultiCaretRange(8, 1, 0), set.Ranges[0]); // the first selection with a direction was right to left
        Assert.Equal(0, set.PrimaryIndex);
        Assert.Equal(new MultiCaretRange(10, 10, 7), set.LastAdded);
        Assert.Equal(8, set.NextOrder);
    }

    [Fact]
    public void ACaretIsToggledByClickingItAgainAndTheLastOneCannotGo()
    {
        var set = MultiCaretSet.Single(2, 2).ToggleCaret(5).ToggleCaret(7);
        Assert.Equal([2, 5, 7], set.Ranges.Select(range => range.Caret));
        set = set.ToggleCaret(5);
        Assert.Equal([2, 7], set.Ranges.Select(range => range.Caret));
        // Removing the primary hands it to the caret added last.
        set = set.ToggleCaret(2);
        Assert.Equal(7, Assert.Single(set.Ranges).Caret);
        Assert.Equal(7, set.Primary.Caret);
        Assert.Same(set, set.ToggleCaret(7));
    }

    [Fact]
    public void RemovingTheLastAddedNeverRemovesThePrimary()
    {
        var set = MultiCaretSet.Single(9, 9).ToggleCaret(1).ToggleCaret(5);
        set = set.RemoveLastAdded();
        Assert.Equal([1, 9], set.Ranges.Select(range => range.Caret));
        set = set.RemoveLastAdded();
        Assert.Equal(9, Assert.Single(set.Ranges).Caret);
        Assert.Same(set, set.RemoveLastAdded());
        Assert.Equal(9, set.ToggleCaret(3).ToggleCaret(4).Collapse().Primary.Caret);
    }

    [Theory]
    [InlineData(0, 2, true)]
    [InlineData(2, 4, false)]   // touching the end of [ab]
    [InlineData(3, 5, true)]    // the caret at 4 is inside
    [InlineData(4, 4, false)]
    [InlineData(5, 7, false)]
    [InlineData(7, 9, true)]
    public void OverlapIsSharingTextOrHoldingACaret(int start, int end, bool overlaps)
    {
        var (_, _, set) = Parse("[ab]cd|efg[hi]");
        Assert.Equal(overlaps, set.Overlaps(start, end));
    }

    [Fact]
    public void TheSetStopsGrowingAtTheCap()
    {
        var set = MultiCaretSet.Create(Enumerable.Range(0, MultiCaretSet.MaximumCarets).Select(i => MultiCaretRange.At(i * 2, i)), 0);
        Assert.True(set.IsFull);
        Assert.Same(set, set.Add(MultiCaretRange.At(1, set.NextOrder)));
        Assert.Same(set, set.ToggleCaret(1));
    }

    // ------------------------------------------------------------------ editing

    [Theory]
    [InlineData("|ab|c|", "x|abx|cx|")]
    [InlineData("[ab]c[de]", "x|cx|")]                // selections are replaced
    [InlineData("[ab][cd]", "x|x|")]                  // touching selections each get the text
    [InlineData("]ab[c", "x|c")]
    public void TypingGoesInAtEveryCaret(string marked, string expected) =>
        Assert.Equal(expected, Edit(marked, (_, set) => MultiCaretEditing.Type(set, "x")));

    [Theory]
    [InlineData("|ab|c|", "|a|")]                     // nothing before offset 0
    [InlineData("a|b|c", "|c")]                       // adjacent carets each remove their own character and then meet
    [InlineData("a\r\n|b|", "a|")]                    // \r\n goes as one
    [InlineData("x\U0001F600|y|", "x|")]              // and so does a surrogate pair
    [InlineData("[ab]c|d", "|d")]
    public void BackspaceRemovesTheCharacterBeforeEachCaret(string marked, string expected) =>
        Assert.Equal(expected, Edit(marked, (text, set) => MultiCaretEditing.Backspace(text, set)));

    [Theory]
    [InlineData("|ab|c|", "|b|")]                     // nothing after the end
    [InlineData("a|\r\nb|\r\nc", "a|b|c")]
    [InlineData("|\U0001F600x|\U0001F600", "|x|")]
    public void DeleteRemovesTheCharacterAfterEachCaret(string marked, string expected) =>
        Assert.Equal(expected, Edit(marked, (text, set) => MultiCaretEditing.Delete(text, set)));

    [Fact]
    public void WholeWordsGoWithCtrlBackspaceAndCtrlDelete()
    {
        Assert.Equal("int | = 1;\nint | = 2;", Edit("int count| = 1;\nint total| = 2;", (text, set) => MultiCaretEditing.Backspace(text, set, word: true)));
        Assert.Equal("int |= 1;\nint |= 2;", Edit("int |count = 1;\nint |total = 2;", (text, set) => MultiCaretEditing.Delete(text, set, word: true)));
    }

    [Fact]
    public void EnterKeepsTheIndentationOfEachLine()
    {
        Assert.Equal("    a\n    |b\n\tc\n\t|", Edit("    a|b\n\tc|", (text, set) => MultiCaretEditing.NewLine(text, set, Lf)));
        // Inside the indentation only what is before the caret is repeated; a CRLF document gets CRLF.
        Assert.Equal("  \r\n  |  x\r\ny\r\n|", Edit("  |  x\r\ny|", (text, set) => MultiCaretEditing.NewLine(text, set, Crlf)));
    }

    [Fact]
    public void TabGoesToTheNextTabStopCountingTabsAsTheyAreDrawn()
    {
        Assert.Equal("    |a\n\t    |b\nab  |", Edit("|a\n\t|b\nab|", (text, set) => MultiCaretEditing.Tab(text, set, Lf)));
        Assert.Equal("\t|a\nb\t|", Edit("|a\nb|", (text, set) => MultiCaretEditing.Tab(text, set, Lf with { ConvertTabsToSpaces = false })));
    }

    [Theory]
    [InlineData("one\ntwo\nthree", "a one|\nb two|\nc three|")]
    [InlineData("one\r\ntwo\r\nthree\r\n", "a one|\nb two|\nc three|")] // a final line break is not a line
    [InlineData("one\ntwo", "a one\ntwo|\nb one\ntwo|\nc one\ntwo|")]  // two lines for three carets: each gets all
    public void PasteSplitsLinesOverTheCaretsWhenTheyMatch(string clipboard, string expected) =>
        Assert.Equal(expected, Edit("a |\nb |\nc |", (_, set) => MultiCaretEditing.Paste(set, clipboard, Lf)));

    [Fact]
    public void PastedLineBreaksFollowTheDocument()
    {
        Assert.Equal("x\r\ny\r\nz|-x\r\ny\r\nz|", Edit("|-|", (_, set) => MultiCaretEditing.Paste(set, "x\ny\nz", Crlf)));
        Assert.Null(MultiCaretEditing.SplitForCarets("a\nb", 1));
        Assert.Equal(["", ""], MultiCaretEditing.SplitForCarets("\n", 2));
    }

    [Fact]
    public void CopyJoinsTheSelectionsOnePerLine()
    {
        var (text, _, set) = Parse("[ab]c|d[ef]");
        Assert.Equal("ab\r\nef", MultiCaretEditing.Copy(text, set, Crlf));
        (text, _, set) = Parse("one| a|\r\ntwo\r\nthree|");
        Assert.Equal("one a\nthree", MultiCaretEditing.Copy(text, set, Lf)); // without a selection: each caret's line, once
    }

    [Fact]
    public void CutRemovesTheSelectionsOrElseWholeLines()
    {
        var (text, plain, set) = Parse("[ab]c|d[ef]");
        var (copied, change) = MultiCaretEditing.Cut(text, set, Lf);
        Assert.Equal("ab\nef", copied);
        Assert.Equal("|c|d|", Apply(plain, change));

        (text, plain, set) = Parse("one|\ntwo\nth|ree|");
        (copied, change) = MultiCaretEditing.Cut(text, set, Lf);
        Assert.Equal("one\nthree", copied);
        Assert.Equal("|two|", Apply(plain, change)); // the last line takes the break before it, so no empty line is left
    }

    // ------------------------------------------------------------------ moving

    [Theory]
    [InlineData("|a\r\n|b|", MultiCaretMove.CharRight, "a|\r\nb|")]       // \r\n is one step; the end stays the end and merges
    [InlineData("|a\r\n|b|", MultiCaretMove.CharLeft, "|a|\r\n|b")]
    [InlineData("x\U0001F600|y|", MultiCaretMove.CharLeft, "x|\U0001F600|y")]
    [InlineData("[ab]c[de]", MultiCaretMove.CharLeft, "|abc|de")]          // a selection collapses to its edge
    [InlineData("[ab]c[de]", MultiCaretMove.CharRight, "ab|cde|")]
    [InlineData("  |int a|", MultiCaretMove.LineStart, "|  |int a")]     // Home goes to the code, then to the start
    [InlineData("|  int a", MultiCaretMove.LineStart, "  |int a")]
    [InlineData("a|b\r\nc|d", MultiCaretMove.LineEnd, "ab|\r\ncd|")]
    public void EveryCaretMoves(string marked, MultiCaretMove move, string expected) => Assert.Equal(expected, Move(marked, move));

    [Fact]
    public void ExtendingKeepsAnchorsAndMergesSelectionsThatMeet()
    {
        Assert.Equal("[a]b[c]d", Move("|ab|cd", MultiCaretMove.CharRight, extend: true));
        Assert.Equal("[abcd]", Move("|ab|cd", MultiCaretMove.LineEnd, extend: true));
        var (text, plain, set) = Parse("a|b|");
        set = MultiCaretMotion.Move(text, set, MultiCaretMove.CharLeft, extend: true, 4);
        Assert.Equal("]a[]b[", Render(plain, set));
        set = MultiCaretMotion.Move(text, set, MultiCaretMove.CharLeft, extend: true, 4);
        Assert.Equal("]ab[", Render(plain, set)); // the two selections overlap now and are one
        Assert.Equal(1, set.Count);
    }

    [Theory]
    [InlineData("int |value = 1;|", MultiCaretMove.WordRight, "int value |= 1;|")]
    [InlineData("a.b|\nc|", MultiCaretMove.WordRight, "a.b\n|c|")]      // from a line's end to the next line
    [InlineData("int value| = 1;", MultiCaretMove.WordLeft, "int |value = 1;")]
    [InlineData("x\r\n|y", MultiCaretMove.WordLeft, "x|\r\ny")]
    [InlineData("|ab", MultiCaretMove.WordLeft, "|ab")]
    public void WordStepsStopAtWordsSymbolsAndLineEnds(string marked, MultiCaretMove move, string expected) => Assert.Equal(expected, Move(marked, move));

    [Theory]
    [InlineData("ab|cd\nxy|", MultiCaretMove.LineUp, "|ab|cd\nxy")]       // up from the first line: to its start
    [InlineData("ab|cd\nxy|", MultiCaretMove.LineDown, "abcd\nxy|")]      // down from the last: to its end, where both meet
    [InlineData("abcdef\nab|cdef\nabcdef|", MultiCaretMove.LineUp, "ab|cdef\nabcdef|\nabcdef")]
    [InlineData("\tx|\nabcdefgh", MultiCaretMove.LineDown, "\tx\nabcde|fgh")]  // tab to column 4, x to 5
    [InlineData("abcdefgh|\n\tx", MultiCaretMove.LineDown, "abcdefgh\n\tx|")]  // clamped to the shorter line
    [InlineData("abcdef|\n\tx", MultiCaretMove.LineDown, "abcdef\n\tx|")]
    [InlineData("ab|\n\tx", MultiCaretMove.LineDown, "ab\n|\tx")]           // a column inside a tab lands before it
    [InlineData("a\U0001F600b|\nabcdef", MultiCaretMove.LineDown, "a\U0001F600b\nabc|def")] // a surrogate pair is one column
    public void VerticalMovesFollowTheVisualColumn(string marked, MultiCaretMove move, string expected) => Assert.Equal(expected, Move(marked, move));

    [Fact]
    public void CaretsAreAddedAboveTheTopmostAndBelowTheBottommost()
    {
        var (text, plain, set) = Parse("abc\n\tx\nab|cdefgh\n12");
        set = MultiCaretMotion.AddVertical(text, set, up: true, 4)!;
        Assert.Equal("abc\n|\tx\nab|cdefgh\n12", Render(plain, set));
        set = MultiCaretMotion.AddVertical(text, set, up: true, 4)!;
        Assert.Equal("|abc\n|\tx\nab|cdefgh\n12", Render(plain, set));
        Assert.Null(MultiCaretMotion.AddVertical(text, set, up: true, 4));
        set = MultiCaretMotion.AddVertical(text, set, up: false, 4)!;
        Assert.Equal("|abc\n|\tx\nab|cdefgh\n12|", Render(plain, set));
        Assert.Null(MultiCaretMotion.AddVertical(text, set, up: false, 4));
        Assert.Equal(2, set.Primary.Caret - "abc\n\tx\n".Length);
        Assert.Equal(new MultiCaretRange(plain.Length, plain.Length, 3), set.LastAdded);
    }

    [Fact]
    public void ColumnsCountTabsToTheNextStop()
    {
        var text = new MultiCaretString("a\tb\t\tc");
        Assert.Equal(0, MultiCaretMotion.VisualColumn(text, 0, 0, 4));
        Assert.Equal(4, MultiCaretMotion.VisualColumn(text, 0, 2, 4));
        Assert.Equal(12, MultiCaretMotion.VisualColumn(text, 0, 5, 4));
        var line = text.LineAt(0);
        Assert.Equal(2, MultiCaretMotion.OffsetAtColumn(text, line, 4, 4));
        Assert.Equal(3, MultiCaretMotion.OffsetAtColumn(text, line, 6, 4));
        Assert.Equal(6, MultiCaretMotion.OffsetAtColumn(text, line, 99, 4));
    }

    // ------------------------------------------------------------------ occurrences

    [Fact]
    public void NextOccurrenceFromACaretSelectsTheWordThenWholeWordsOfTheSameCase()
    {
        var (text, plain, set) = Parse("var id| = idle + ID + id;\nreturn id;");
        var found = MultiCaretSearch.SelectNext(text, set)!;
        Assert.Equal("var [id] = idle + ID + id;\nreturn id;", Render(plain, found.Set));
        Assert.True(found.Set.MatchesWholeWords);
        found = MultiCaretSearch.SelectNext(text, found.Set)!;
        Assert.Equal("var [id] = idle + ID + [id];\nreturn id;", Render(plain, found.Set));
        Assert.Equal(new MultiCaretRange(21, 23, 1), found.Shown);
        found = MultiCaretSearch.SelectNext(text, found.Set)!;
        Assert.Equal("var [id] = idle + ID + [id];\nreturn [id];", Render(plain, found.Set));
        Assert.Null(MultiCaretSearch.SelectNext(text, found.Set)); // every whole-word occurrence is taken
        Assert.Equal(0, found.Set.Primary.Order);
    }

    [Fact]
    public void NextOccurrenceGoesRoundToTheTop()
    {
        var (text, plain, set) = Parse("ab x ab x [ab]");
        var found = MultiCaretSearch.SelectNext(text, set)!;
        Assert.Equal("[ab] x ab x [ab]", Render(plain, found.Set));
        found = MultiCaretSearch.SelectNext(text, found.Set)!;
        Assert.Equal("[ab] x [ab] x [ab]", Render(plain, found.Set));
    }

    [Fact]
    public void NextOccurrenceFromASelectionMatchesThePlainText()
    {
        var (text, plain, set) = Parse("[id] = idle + Id;");
        var found = MultiCaretSearch.SelectNext(text, set)!;
        Assert.False(found.Set.MatchesWholeWords);
        Assert.Equal("[id] = [id]le + Id;", Render(plain, found.Set));
        Assert.Null(MultiCaretSearch.SelectNext(text, found.Set));
        Assert.Null(MultiCaretSearch.SelectNext(new MultiCaretString("  "), MultiCaretSet.Single(1, 1))); // no word at the caret
    }

    [Fact]
    public void EveryOccurrenceKeepsThePrimaryWhereItWas()
    {
        var (text, plain, set) = Parse("id = id|.Next(id2, id);");
        var found = MultiCaretSearch.SelectAll(text, set)!;
        Assert.Equal("[id] = [id].Next(id2, [id]);", Render(plain, found.Set));
        Assert.Equal(3, found.Found);
        Assert.False(found.Capped);
        Assert.Equal(5, found.Set.Primary.Start);
        Assert.Null(MultiCaretSearch.SelectAll(new MultiCaretString("a + b"), MultiCaretSet.Single(2, 2)));
    }

    [Fact]
    public void EveryOccurrenceStopsAtTheCapAndSaysSo()
    {
        var text = new MultiCaretString(string.Concat(Enumerable.Repeat("ab ", MultiCaretSet.MaximumCarets + 5)));
        var found = MultiCaretSearch.SelectAll(text, MultiCaretSet.Single(0, 0))!;
        Assert.True(found.Capped);
        Assert.Equal(MultiCaretSet.MaximumCarets, found.Found);
        Assert.Equal(MultiCaretSet.MaximumCarets, found.Set.Count);
        Assert.Null(MultiCaretSearch.SelectNext(text, found.Set));
    }

    [Fact]
    public void LinesAreReadAsTheEditorCountsThem()
    {
        var text = new MultiCaretString("a\r\nbc\rd\n");
        Assert.Equal(new MultiCaretLine(1, 0, 1, 2), text.LineAt(0));
        Assert.Equal(new MultiCaretLine(1, 0, 1, 2), text.LineAt(2));
        Assert.Equal(new MultiCaretLine(2, 3, 5, 1), text.LineAt(5));
        Assert.Equal(new MultiCaretLine(3, 6, 7, 1), text.Line(3));
        Assert.Equal(new MultiCaretLine(4, 8, 8, 0), text.LineAt(8));
        Assert.Null(text.Line(5));
        Assert.Null(text.Line(0));
    }
}
