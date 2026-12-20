using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

/// <summary>Bookmarks stay on their lines as the text above, within and below them changes, and are kept per workspace.</summary>
public sealed class BookmarkAnchorTests
{
    private const string Text = "one\ntwo\nthree\nfour\nfive\n";

    [Fact]
    public void LinesInsertedAboveMoveABookmarkDown()
    {
        Assert.Equal([1, 5, 6], LineAnchors.Follow(Text, "one\nnew\nnew\ntwo\nthree\nfour\nfive\n", [1, 3, 4]));
        // Enter at the end of line one, and at the start of line two, put an empty line between them.
        Assert.Equal([1, 3], LineAnchors.Follow(Text, "one\n\ntwo\nthree\nfour\nfive\n", [1, 2]));
        // Enter in the middle of a line moves the lines below it, not the line itself.
        Assert.Equal([2, 4], LineAnchors.Follow(Text, "one\ntw\no\nthree\nfour\nfive\n", [2, 3]));
    }

    [Fact]
    public void LinesRemovedAboveMoveABookmarkUp() =>
        Assert.Equal([1, 2, 3], LineAnchors.Follow(Text, "one\nfour\nfive\n", [1, 4, 5]));

    [Fact]
    public void ABookmarkOnARemovedLineGoesToWhereTheRemovalBegan()
    {
        // "three" and "four" are removed: a bookmark on either is now on the line that took their place.
        Assert.Equal([3, 3, 3], LineAnchors.Follow(Text, "one\ntwo\nfive\n", [3, 4, 5]));
        Assert.Equal([2], LineAnchors.Follow(Text, "one\nfour\nfive\n", [3]));
    }

    [Fact]
    public void SeveralEditsAtOnceLeaveTheLinesBetweenThemInPlace()
    {
        // A replace across a file sets its whole text once: foo becomes bar on lines 1 and 3, and line 2 is untouched.
        Assert.Equal([1, 2, 3], LineAnchors.Follow("foo\nkeep\nfoo\n", "bar\nkeep\nbar\n", [1, 2, 3]));
        // An edit that adds a line above and one that removes a line below: the lines between move by the first only, and
        // a bookmark on the removed line goes to the line that took its place.
        Assert.Equal([1, 3, 4, 5, 6, 6], LineAnchors.Follow(Text + "six\n", "one\nnew\ntwo\nthree\nfour\nsix\n", [1, 2, 3, 4, 5, 6]));
        // Two lines changed with unchanged ones between, in CRLF text.
        Assert.Equal([2, 3, 4], LineAnchors.Follow("a\r\nx\r\nb\r\nx\r\nc\r\n", "a\r\ny\r\nb\r\ny\r\nc\r\n", [2, 3, 4]));
    }

    [Fact]
    public void TypingWithinALineOrBelowItMovesNothing()
    {
        Assert.Equal([2, 3], LineAnchors.Follow(Text, "one\ntwo and more\nthree\nfour\nfive\n", [2, 3]));
        Assert.Equal([2], LineAnchors.Follow(Text, Text + "six\n", [2]));
        Assert.Equal([2], LineAnchors.Follow(Text, Text, [2]));
    }

    [Fact]
    public void CrlfTextIsFollowedTheSameWay() =>
        Assert.Equal([4], LineAnchors.Follow("a\r\nb\r\nc\r\n", "a\r\nnew\r\nb\r\nc\r\n", [3]));

    [Fact]
    public void ALineTextIsTheLineTrimmed()
    {
        Assert.Equal("int count;", LineAnchors.LineText("class A\r\n{\r\n    int count;\r\n}", 3));
        Assert.Equal("", LineAnchors.LineText("a", 4));
        Assert.Equal("", LineAnchors.LineText("a", 0));
    }

    [Fact]
    public async Task BookmarksAreKeptPerWorkspace()
    {
        var directory = Path.Combine(Path.GetTempPath(), "wpfstudio-bookmarks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new WorkspaceStateStore<BookmarkItem>("bookmarks", directory);
            await store.SaveAsync(@"C:\work\Shop.sln", [new(@"C:\work\Order.cs", 12, "Total"), new(@"C:\work\Cart.cs", 3)]);
            Assert.Equal([new(@"C:\work\Order.cs", 12, "Total"), new(@"C:\work\Cart.cs", 3, "")], await store.LoadAsync(@"C:\work\Shop.sln"));
            Assert.Empty(await store.LoadAsync(@"C:\work\Other.sln"));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
