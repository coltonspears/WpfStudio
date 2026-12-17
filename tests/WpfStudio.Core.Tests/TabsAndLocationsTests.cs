using WpfStudio.Core.Documents;

namespace WpfStudio.Core.Tests;

/// <summary>Pinned tabs, the closed-tab stack behind "Reopen closed tab", and the places "Recent locations" lists.</summary>
public sealed class TabsAndLocationsTests
{
    private sealed record Tab(string Name, bool Pinned = false, bool Dirty = false);

    private static readonly Tab A = new("A"), B = new("B", Pinned: true), C = new("C", Dirty: true), D = new("D"), E = new("E", Pinned: true);

    [Fact]
    public void PinnedTabsComeFirstAndEachGroupKeepsItsOrder() =>
        Assert.Equal([B, E, A, C, D], TabOrder.PinnedFirst([A, B, C, D, E], tab => tab.Pinned));

    [Fact]
    public void CloseCommandsNeverClosePinnedTabs()
    {
        IReadOnlyList<Tab> shown = [B, E, A, C, D];
        IReadOnlyList<Tab> Close(Tab? target, TabCloseKind kind) => TabOrder.ToClose(shown, target, kind, tab => tab.Pinned, tab => tab.Dirty);
        Assert.Equal([A, C, D], Close(null, TabCloseKind.All));
        Assert.Equal([A, D], Close(C, TabCloseKind.Others));
        Assert.Equal([A, C, D], Close(B, TabCloseKind.Others));
        Assert.Equal([D], Close(C, TabCloseKind.ToTheRight));
        Assert.Equal([A, C, D], Close(B, TabCloseKind.ToTheRight));
        Assert.Empty(Close(D, TabCloseKind.ToTheRight));
        Assert.Equal([A, D], Close(null, TabCloseKind.Saved));
        Assert.Empty(Close(null, TabCloseKind.Others));
        Assert.Empty(Close(new Tab("Elsewhere"), TabCloseKind.ToTheRight));
    }

    [Fact]
    public void ReopeningGivesBackTheNewestClosedTabThatIsNotOpen()
    {
        var stack = new ClosedTabStack();
        stack.Push(new("a.cs", 10));
        stack.Push(new("b.cs", 20, 300.5, WasPinned: true));
        stack.Push(new("c.cs", 30));
        var open = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "C.CS" };
        Assert.Equal(new ClosedTab("b.cs", 20, 300.5, true), stack.Pop(open.Contains, _ => true));
        Assert.Equal(new ClosedTab("a.cs", 10), stack.Pop(open.Contains, _ => true));
        Assert.Null(stack.Pop(open.Contains, _ => true));
        Assert.Equal(0, stack.Count);
    }

    [Fact]
    public void AFileClosedAgainIsRememberedOnceAndDeletedFilesAreSkipped()
    {
        var stack = new ClosedTabStack(capacity: 3);
        for (int i = 0; i < 5; i++) stack.Push(new($"f{i}.cs", i));
        Assert.Equal(["f4.cs", "f3.cs", "f2.cs"], stack.Items.Select(tab => tab.Path));
        stack.Push(new("F3.cs", 99));
        Assert.Equal(["F3.cs", "f4.cs", "f2.cs"], stack.Items.Select(tab => tab.Path));
        Assert.Equal("f2.cs", stack.Pop(_ => false, path => path != "F3.cs" && path != "f4.cs")!.Path);
    }

    [Fact]
    public void ATextChangeIsWhereTwoTextsDiffer()
    {
        Assert.Equal(new TextChange(3, 0, 2), TextChange.Between("abcdef", "abcXYdef"));
        Assert.Equal(new TextChange(1, 3, 0), TextChange.Between("abcdef", "aef"));
        Assert.Equal(new TextChange(2, 2, 1), TextChange.Between("abcdef", "abZef"));
        Assert.Equal(new TextChange(4, 0, 0), TextChange.Between("same", "same"));
        Assert.Equal(new TextChange(0, 0, 3), TextChange.Between("", "new"));
    }

    [Fact]
    public void NearbyPlacesInOneFileAreOneEntryNewestFirst()
    {
        var text = string.Join("\n", Enumerable.Range(1, 40).Select(line => $"line {line}"));
        int Line(int number) => text.IndexOf($"line {number}\n", StringComparison.Ordinal);
        var locations = new RecentLocations();
        locations.Record("A.cs", Line(5), text, isEdit: true);
        locations.Record("A.cs", Line(7), text, isEdit: false);      // Within three lines: replaces the edit, and stays an edit.
        locations.Record("B.cs", 0, "other", isEdit: false);
        locations.Record("a.cs", Line(30), text, isEdit: false);     // Far away in the same file: a place of its own.
        Assert.Equal([("a.cs", Line(30), false), ("B.cs", 0, false), ("A.cs", Line(7), true)],
            locations.Items.Select(item => (item.Path, item.Offset, item.IsEdit)));
        locations.Record("A.cs", Line(9), text, isEdit: true);
        Assert.Equal(3, locations.Items.Count);
        Assert.Equal(("A.cs", Line(9)), (locations.Items[0].Path, locations.Items[0].Offset));
    }

    [Fact]
    public void PlacesFollowEditsBeforeThemAndAreCappedAtTheNewest()
    {
        var locations = new RecentLocations(capacity: 2);
        locations.Record("A.cs", 50, new string('x', 100), isEdit: true);
        locations.Shift("a.cs", new TextChange(10, 0, 5));
        Assert.Equal(55, locations.Items[0].Offset);
        locations.Shift("A.cs", new TextChange(60, 4, 0));            // After the place: no move.
        Assert.Equal(55, locations.Items[0].Offset);
        locations.Shift("A.cs", new TextChange(50, 10, 1));           // The place's text was replaced: it goes to where that was.
        Assert.Equal(50, locations.Items[0].Offset);
        locations.Shift("B.cs", new TextChange(0, 0, 100));           // Another file's edit.
        Assert.Equal(50, locations.Items[0].Offset);
        locations.Record("B.cs", 0, "", isEdit: false);
        locations.Record("C.cs", 0, "", isEdit: false);
        Assert.Equal(["C.cs", "B.cs"], locations.Items.Select(item => item.Path));
        locations.Forget("c.cs");
        Assert.Equal(["B.cs"], locations.Items.Select(item => item.Path));
    }
}
