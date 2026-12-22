using WpfStudio.Core.Text.ClipboardHistory;

namespace WpfStudio.Core.Tests;

/// <summary>The bounded, memory-only list of editor copies and how the picker describes its entries.</summary>
public sealed class ClipboardHistoryStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    private static ClipboardHistoryEntry Copy(string text, int secondsAgo = 0, string? source = null, ClipboardHistoryShape shape = ClipboardHistoryShape.Text) =>
        new(text, Now.AddSeconds(-secondsAgo), source, shape);

    [Fact]
    public void CopiesAreListedNewestFirst()
    {
        var store = new ClipboardHistoryStore();
        Assert.True(store.Add(Copy("first")));
        Assert.True(store.Add(Copy("second")));
        Assert.Equal(["second", "first"], store.Entries.Select(entry => entry.Text));
    }

    [Fact]
    public void ACopyOfListedTextMovesThatEntryToTheFrontWithItsNewSource()
    {
        var store = new ClipboardHistoryStore();
        store.Add(Copy("alpha", source: "A.cs"));
        store.Add(Copy("beta"));
        store.Add(Copy("alpha", source: "B.cs", shape: ClipboardHistoryShape.WholeLine));
        Assert.Equal(["alpha", "beta"], store.Entries.Select(entry => entry.Text));
        Assert.Equal("B.cs", store.Entries[0].SourcePath);
        Assert.Equal(ClipboardHistoryShape.WholeLine, store.Entries[0].Shape);
    }

    [Fact]
    public void OnlyTheNewestThirtyAreKept()
    {
        var store = new ClipboardHistoryStore();
        for (var i = 0; i < 35; i++) store.Add(Copy("copy " + i));
        Assert.Equal(ClipboardHistoryStore.DefaultCapacity, store.Count);
        Assert.Equal("copy 34", store.Entries[0].Text);
        Assert.Equal("copy 5", store.Entries[^1].Text);
    }

    [Fact]
    public void EmptyAndOversizedCopiesAreNotKept()
    {
        var store = new ClipboardHistoryStore(maxLength: 10);
        Assert.False(store.Add(Copy("")));
        Assert.False(store.Add(Copy(new string('x', 11))));
        Assert.True(store.Add(Copy(new string('x', 10))));
        Assert.Equal(1, store.Count);
        // The real limit is a mebibyte of characters.
        var real = new ClipboardHistoryStore();
        Assert.False(real.Add(Copy(new string('y', ClipboardHistoryStore.DefaultMaxLength + 1))));
        Assert.Equal(0, real.Count);
    }

    [Fact]
    public void EntriesCanBeRemovedOneByOneOrAllAtOnce()
    {
        var store = new ClipboardHistoryStore();
        store.Add(Copy("one"));
        store.Add(Copy("two"));
        store.Add(Copy("three"));
        Assert.True(store.Remove(store.Entries[1]));
        Assert.Equal(["three", "one"], store.Entries.Select(entry => entry.Text));
        Assert.False(store.Remove(Copy("never copied")));
        store.Clear();
        Assert.Empty(store.Entries);
    }

    [Fact]
    public void TheSystemClipboardsTextIsShownFirstOnlyWhenTheHistoryLacksIt()
    {
        var store = new ClipboardHistoryStore();
        store.Add(Copy("in history"));
        var listed = store.WithClipboard("from another application", Now);
        Assert.Equal(["from another application", "in history"], listed.Select(entry => entry.Text));
        Assert.True(listed[0].IsFromClipboard);
        Assert.Equal(1, store.Count); // Showing it does not keep it.

        Assert.Equal(["in history"], store.WithClipboard("in history", Now).Select(entry => entry.Text));
        Assert.Equal(["in history"], store.WithClipboard(null, Now).Select(entry => entry.Text));
        Assert.Equal(["in history"], store.WithClipboard("", Now).Select(entry => entry.Text));
        Assert.Empty(new ClipboardHistoryStore(maxLength: 5).WithClipboard("too long", Now));
    }

    [Fact]
    public void PastingTheClipboardsTextKeepsItAsAnOrdinaryEntry()
    {
        var store = new ClipboardHistoryStore();
        var shown = store.WithClipboard("outside", Now)[0];
        Assert.True(store.MoveToFront(shown));
        Assert.False(store.Entries[0].IsFromClipboard);
        Assert.Equal("outside", store.Entries[0].Text);
    }

    [Theory]
    [InlineData("var x = 1;", "var x = 1;")]
    [InlineData("\n\n   if (ready)\n    Run();", "if (ready)")]
    [InlineData("\tint\tvalue;", "int→value;")]
    [InlineData("   \n\t", "(whitespace)")]
    [InlineData("", "(empty)")]
    [InlineData("line\r\nnext", "line")]
    public void TheFirstLineWithTextIsShownTrimmedWithTabsVisible(string text, string expected) => Assert.Equal(expected, ClipboardHistorySummary.FirstLine(text));

    [Fact]
    public void AVeryLongFirstLineEndsInAnEllipsis()
    {
        var line = ClipboardHistorySummary.FirstLine(new string('a', 500));
        Assert.Equal(ClipboardHistorySummary.MaxFirstLine + 1, line.Length);
        Assert.EndsWith("…", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("one", 1)]
    [InlineData("one\n", 1)]
    [InlineData("one\r\ntwo", 2)]
    [InlineData("one\ntwo\n\n", 3)]
    public void LinesAreCountedAsAReaderCountsThem(string text, int lines) => Assert.Equal(lines, ClipboardHistorySummary.LineCount(text));

    [Fact]
    public void TheSizeSaysLinesAndCharacters()
    {
        Assert.Equal("1 line · 1 character", ClipboardHistorySummary.Size("x"));
        Assert.Equal("2 lines · 7 characters", ClipboardHistorySummary.Size("abc\ndef"));
        Assert.Equal("1 line · 1.5K characters", ClipboardHistorySummary.Size(new string('x', 1500)));
        Assert.Equal("1 line · 1.2M characters", ClipboardHistorySummary.Size(new string('x', 1_200_000)));
    }

    [Fact]
    public void TheEntrySaysHowLongAgoAndWhereItCameFrom()
    {
        Assert.Equal("just now", ClipboardHistorySummary.Ago(Now.AddSeconds(-5), Now));
        Assert.Equal("3 min ago", ClipboardHistorySummary.Ago(Now.AddMinutes(-3), Now));
        Assert.Equal("just now", ClipboardHistorySummary.Ago(Now.AddMinutes(1), Now)); // A clock set back reads as now.
        var path = Path.Combine(Path.GetTempPath(), "Views", "MainWindow.xaml");
        Assert.Equal("MainWindow.xaml", ClipboardHistorySummary.Source(Copy("x", source: path)));
        Assert.Equal("", ClipboardHistorySummary.Source(Copy("x")));
        Assert.Equal("Clipboard", ClipboardHistorySummary.Source(new ClipboardHistoryEntry("x", Now, IsFromClipboard: true)));
        Assert.Equal("column", ClipboardHistorySummary.ShapeLabel(ClipboardHistoryShape.Rectangular));
        Assert.Equal("", ClipboardHistorySummary.ShapeLabel(ClipboardHistoryShape.Text));
    }

    [Fact]
    public void TheFilterMatchesTextOrFileNameIgnoringCase()
    {
        var entry = Copy("public int Count { get; }", source: Path.Combine(Path.GetTempPath(), "CounterViewModel.cs"));
        Assert.True(ClipboardHistorySummary.Matches(entry, ""));
        Assert.True(ClipboardHistorySummary.Matches(entry, "COUNT"));
        Assert.True(ClipboardHistorySummary.Matches(entry, "viewmodel"));
        Assert.False(ClipboardHistorySummary.Matches(entry, "private"));
        // Only the start of a huge entry is searched, so typing stays quick.
        var huge = Copy(new string('a', 100) + "needle");
        Assert.False(ClipboardHistorySummary.Matches(huge, "needle", searchLimit: 50));
        Assert.True(ClipboardHistorySummary.Matches(huge, "needle"));
    }
}
