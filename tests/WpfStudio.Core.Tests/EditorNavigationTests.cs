using WpfStudio.Core.Documents;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

/// <summary>Growing a selection, going back to the last edit, and reading a stack trace, without an editor.</summary>
public sealed class EditorNavigationTests
{
    /// <summary>Every step the selection takes from the caret at | until the whole text is selected.</summary>
    private static List<string> Steps(string marked, params TextRange[] syntax)
    {
        int start = marked.IndexOf('|'), length = 0;
        var text = marked.Remove(start, 1);
        var steps = new List<string>();
        while (SelectionRanges.Next(text, start, length, syntax) is { } next)
        {
            Assert.True(next.Length > length && next.Start <= start && next.End >= start + length);
            steps.Add(text.Substring(next.Start, next.Length));
            (start, length) = (next.Start, next.Length);
        }
        Assert.Equal(text, steps[^1]);
        return steps;
    }

    [Fact]
    public void PlainTextGrowsByWordQuotesBracketsAndLine()
    {
        var steps = Steps("""{ "name": "Ada Love|lace", "tags": ["a", "b"] }""");
        Assert.Equal(["Lovelace", "Ada Lovelace", "\"Ada Lovelace\""], steps.Take(3));
        Assert.Contains("""  "tags": [1, 2]""".Trim(), Steps("{\n  \"tags\": [1, |2]\n}"));
        Assert.Equal(["2", "1, 2", "[1, 2]"], Steps("{\n  \"tags\": [1, |2]\n}").Take(3));
    }

    [Fact]
    public void SyntaxDecidesTheStepsWhereThereIsAny()
    {
        // The bracket pair in the string would otherwise come between the word and the string.
        Assert.Equal(["word", "\"(a word)\"", "Run(\"(a word)\");"], Steps("Run(\"(a wo|rd)\");", new TextRange(4, 10)));
    }

    [Fact]
    public void AnEmptyTextHasNothingToSelect() => Assert.Null(SelectionRanges.Next("", 0, 0));

    [Fact]
    public void TheLastEditIsReturnedToAndThenTheOnesBeforeIt()
    {
        var history = new EditHistory();
        static NavigationLocation At(string path, int line) => new(path, line * 10, line);
        Assert.Null(history.Previous(null));
        history.Record(At("a.cs", 10));
        history.Record(At("a.cs", 12)); // One place.
        history.Record(At("b.cs", 3));
        history.Record(At("a.cs", 200));
        Assert.Equal(3, history.Count);

        Assert.Equal(200, history.Previous(At("c.cs", 1))!.Line);
        Assert.Equal("b.cs", history.Previous(At("a.cs", 200))!.Path);
        Assert.Equal(12, history.Previous(At("b.cs", 3))!.Line);
        Assert.Equal(200, history.Previous(At("a.cs", 12))!.Line);
        // Having looked elsewhere in between, the newest one is wanted again.
        Assert.Equal(200, history.Previous(At("c.cs", 80))!.Line);
        // Asked for while still there, the one before it.
        history.Record(At("a.cs", 200));
        Assert.Equal("b.cs", history.Previous(At("a.cs", 201))!.Path);

        history.Forget("B.cs");
        Assert.Equal(2, history.Count);
    }

    [Fact]
    public void FramesAreReadWithTheNamesTheSourceUses()
    {
        var frames = StackTraceText.Parse("""
            2026-12-01 10:22:01 [ERR] Unhandled
            System.InvalidOperationException: Sequence contains no elements
               at System.Linq.ThrowHelper.ThrowNoElementsException()
               at System.Linq.Enumerable.First[TSource](IEnumerable`1 source)
               at Shop.Cart.<>c.<Total>b__4_0(Line line) in C:\src\Shop\Cart.cs:line 31
               at Shop.Cart.<LoadAsync>d__7.MoveNext() in C:\src\Shop App (2)\Cart.cs:line 58
            --- End of stack trace from previous location ---
               at Shop.Cart.<Total>g__Add|4_1(Int32 count)
               at Shop.Store`1.Nested.get_Count()
               at Shop.Store`1..ctor(String name, Func`2 load) in /home/ci/shop/Store.cs:line 12
               bei Shop.Kasse.Öffnen(Object sender, EventArgs e) in D:\Kasse\Kasse.cs:Zeile 7.
            """);

        Assert.Equal(
            [("System.Linq.ThrowHelper", "ThrowNoElementsException"), ("System.Linq.Enumerable", "First"), ("Shop.Cart", "Total"), ("Shop.Cart", "LoadAsync"),
             ("Shop.Cart", "Total"), ("Shop.Store.Nested", "Count"), ("Shop.Store", "Store"), ("Shop.Kasse", "Öffnen")],
            frames.Select(frame => (frame.Type, frame.Method)));
        Assert.Equal((@"C:\src\Shop\Cart.cs", 31), (frames[2].Path, frames[2].Line));
        Assert.Equal((@"C:\src\Shop App (2)\Cart.cs", 58), (frames[3].Path, frames[3].Line));
        Assert.Null(frames[4].Path);
        Assert.Equal(("/home/ci/shop/Store.cs", 12), (frames[6].Path, frames[6].Line));
        Assert.Equal((@"D:\Kasse\Kasse.cs", 7), (frames[7].Path, frames[7].Line));
        Assert.Equal("at Shop.Cart.<>c.<Total>b__4_0(Line line) in C:\\src\\Shop\\Cart.cs:line 31", frames[2].Text);
    }

    [Fact]
    public void TextWithoutFramesGivesNone()
    {
        Assert.Empty(StackTraceText.Parse("Meet me at the shop (the old one) in an hour.\nat noon"));
        Assert.Equal("System.ArgumentNullException: Value cannot be null.", StackTraceText.Headline("fail: System.ArgumentNullException: Value cannot be null.\r\n   at A.B()"));
        Assert.Null(StackTraceText.Headline("nothing here"));
    }
}
