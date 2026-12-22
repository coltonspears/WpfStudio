using WpfStudio.Core.Documents;

namespace WpfStudio.Core.Tests;

public sealed class SplitViewBookTests
{
    private const string View = @"C:\Repo\Views\MainWindow.xaml";
    private const string Other = @"C:\Repo\Views\OrdersView.xaml";

    [Fact]
    public void AFileOpensSplitOnlyWhenChosenOrWhenEveryFileShould()
    {
        var book = new SplitViewBook();
        Assert.False(book.IsSplit(View, splitEveryFile: false));
        Assert.True(book.IsSplit(View, splitEveryFile: true));
        Assert.False(book.Contains(View));
        Assert.True(book.SetSplit(View, true));
        Assert.False(book.SetSplit(View, true));
        Assert.True(book.Contains(View.ToUpperInvariant()));
        Assert.True(book.IsSplit(View.ToLowerInvariant(), splitEveryFile: false));
        // A file the user turned back off stays off even when every other file opens split.
        Assert.True(book.SetSplit(View, false));
        Assert.False(book.IsSplit(View, splitEveryFile: true));
        Assert.True(book.IsSplit(Other, splitEveryFile: true));
    }

    [Fact]
    public void ANewFileTakesTheLastLayoutButNotAFoldedSide()
    {
        var book = new SplitViewBook();
        var stacked = new SplitLayout(SplitOrientation.Stacked, 0.3, PreviewFirst: true, Collapsed: SplitSide.Preview);
        Assert.True(book.SetLayout(View, true, stacked));
        Assert.Equal(stacked, book.LayoutFor(View));
        Assert.Equal(stacked with { Collapsed = SplitSide.None }, book.LayoutFor(Other));
        Assert.False(book.SetLayout(View, true, stacked));
        Assert.Equal(new SplitDocumentState(Other, false, stacked with { Collapsed = SplitSide.None }), book.StateFor(Other, splitEveryFile: false));
    }

    [Fact]
    public void ChangingTheLayoutOfAFileSplitForEveryFilePinsItsSplit()
    {
        var book = new SplitViewBook();
        book.SetLayout(View, true, new(Ratio: 0.7));
        Assert.True(book.IsSplit(View, splitEveryFile: false));
    }

    [Theory]
    [InlineData(double.NaN, SplitLayout.DefaultRatio)]
    [InlineData(double.PositiveInfinity, SplitLayout.DefaultRatio)]
    [InlineData(-3, SplitLayout.MinimumRatio)]
    [InlineData(0.05, SplitLayout.MinimumRatio)]
    [InlineData(0.99, SplitLayout.MaximumRatio)]
    [InlineData(0.4, 0.4)]
    public void RatiosAreKeptWhereASplitterCanShowThem(double ratio, double expected) =>
        Assert.Equal(expected, new SplitLayout(Ratio: ratio).Normalize().Ratio);

    [Fact]
    public void UnknownEnumValuesFromAHandEditedFileFallBackToTheDefaults()
    {
        var layout = new SplitLayout((SplitOrientation)7, 0.5, false, (SplitSide)9).Normalize();
        Assert.Equal(SplitOrientation.SideBySide, layout.Orientation);
        Assert.Equal(SplitSide.None, layout.Collapsed);
    }

    [Theory]
    [InlineData(300, 100, 0.75)]
    [InlineData(10, 990, SplitLayout.MinimumRatio)]
    [InlineData(0, 0, 0.6)]
    [InlineData(double.NaN, 100, 0.6)]
    public void ADragSetsTheRatioFromTheSizesTheSidesWereLeftAt(double markup, double preview, double expected) =>
        Assert.Equal(expected, new SplitLayout(Ratio: 0.6).RatioFromSizes(markup, preview), 3);

    [Fact]
    public void TheSnapshotLoadsBackToTheSameBook()
    {
        var book = new SplitViewBook();
        book.SetSplit(View, true);
        book.SetLayout(Other, false, new(SplitOrientation.Stacked, 0.25));
        var copy = new SplitViewBook();
        copy.Load(book.Snapshot());
        Assert.Equal(book.Snapshot(), copy.Snapshot());
        Assert.True(copy.IsSplit(View, false));
        Assert.Equal(SplitLayout.Default, copy.LayoutFor(View));
        Assert.Equal(new SplitLayout(SplitOrientation.Stacked, 0.25), copy.LastLayout);
        Assert.Equal(SplitViewBook.LastLayoutKey, copy.Snapshot()[^1].Path);
    }

    [Fact]
    public void OnlyTheMostRecentFilesAreKept()
    {
        var book = new SplitViewBook();
        for (int index = 0; index < SplitViewBook.MaximumFiles + 20; index++) book.SetSplit($@"C:\Repo\View{index}.xaml", true);
        Assert.Equal(SplitViewBook.MaximumFiles, book.Count);
        Assert.False(book.IsSplit(@"C:\Repo\View0.xaml", false));
        Assert.True(book.IsSplit($@"C:\Repo\View{SplitViewBook.MaximumFiles + 19}.xaml", false));
        var copy = new SplitViewBook();
        copy.Load(book.Snapshot());
        Assert.Equal(book.Snapshot(), copy.Snapshot());
    }

    [Fact]
    public async Task TheBookSurvivesTheWorkspaceStateStore()
    {
        string root = Path.Combine(Path.GetTempPath(), "WpfStudio-SplitBook-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new WorkspaceStateStore<SplitDocumentState>("split-views", root);
            var book = new SplitViewBook();
            book.SetLayout(View, true, new(SplitOrientation.Stacked, 0.35, PreviewFirst: true, Collapsed: SplitSide.Markup));
            await store.SaveAsync(@"C:\Repo\App.sln", book.Snapshot());
            var loaded = new SplitViewBook();
            loaded.Load(await store.LoadAsync(@"C:\Repo\App.sln"));
            Assert.Equal(book.Snapshot(), loaded.Snapshot());
            Assert.Empty(await store.LoadAsync(@"C:\Repo\Other.sln"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void EntriesWithoutAPathOrLayoutAreIgnored()
    {
        var book = new SplitViewBook();
        book.Load([new("", true, SplitLayout.Default), new(View, true, null!)]);
        Assert.Equal(0, book.Count);
        Assert.False(book.SetSplit("", true));
        Assert.False(book.SetSplit(SplitViewBook.LastLayoutKey, true));
    }
}
