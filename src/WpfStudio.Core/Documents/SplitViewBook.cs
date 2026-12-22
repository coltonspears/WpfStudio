namespace WpfStudio.Core.Documents;

/// <summary>How the markup and the preview of a split XAML tab share the tab.</summary>
public enum SplitOrientation { SideBySide, Stacked }

/// <summary>The side of a split that is folded to a thin bar, if any.</summary>
public enum SplitSide { None, Markup, Preview }

/// <summary>
/// The arrangement of one split tab. <see cref="Ratio"/> is the markup's share of the space the two sides divide,
/// whichever side it is drawn on; <see cref="PreviewFirst"/> draws the preview left of (or above) the markup.
/// </summary>
public sealed record SplitLayout(SplitOrientation Orientation = SplitOrientation.SideBySide, double Ratio = SplitLayout.DefaultRatio,
    bool PreviewFirst = false, SplitSide Collapsed = SplitSide.None)
{
    public const double DefaultRatio = 0.5, MinimumRatio = 0.15, MaximumRatio = 0.85;
    public static SplitLayout Default { get; } = new();

    /// <summary>A ratio a hand-edited or older file holds is brought into the range a splitter can show.</summary>
    public SplitLayout Normalize()
    {
        var ratio = double.IsFinite(Ratio) ? Math.Clamp(Ratio, MinimumRatio, MaximumRatio) : DefaultRatio;
        var orientation = Enum.IsDefined(Orientation) ? Orientation : SplitOrientation.SideBySide;
        var collapsed = Enum.IsDefined(Collapsed) ? Collapsed : SplitSide.None;
        return ratio == Ratio && orientation == Orientation && collapsed == Collapsed ? this : this with { Ratio = ratio, Orientation = orientation, Collapsed = collapsed };
    }

    /// <summary>The markup's share after a splitter drag left the two sides at these sizes; the old ratio when they say nothing.</summary>
    public double RatioFromSizes(double markup, double preview) =>
        double.IsFinite(markup) && double.IsFinite(preview) && markup >= 0 && preview >= 0 && markup + preview > 1
            ? Math.Clamp(markup / (markup + preview), MinimumRatio, MaximumRatio) : Ratio;
}

/// <summary>One file's remembered split, as saved per workspace. <see cref="Path"/> <c>*</c> holds the last layout chosen.</summary>
public sealed record SplitDocumentState(string Path, bool IsSplit, SplitLayout Layout);

/// <summary>
/// Which XAML files of a workspace are shown split with their preview, and how. Files keep their own layout; a file the
/// book does not know takes the layout chosen last, and opens split only when every XAML file should. The book keeps the
/// files touched most recently, so the saved file stays small however many files a long-lived workspace has seen.
/// </summary>
public sealed class SplitViewBook
{
    public const string LastLayoutKey = "*";
    public const int MaximumFiles = 300;
    private readonly Dictionary<string, (SplitDocumentState State, long Touched)> _files = new(StringComparer.OrdinalIgnoreCase);
    private long _clock;

    /// <summary>The layout a file without its own takes: the last one chosen in any file.</summary>
    public SplitLayout LastLayout { get; private set; } = SplitLayout.Default;
    public int Count => _files.Count;
    /// <summary>Whether the file has a split or layout of its own.</summary>
    public bool Contains(string path) => _files.ContainsKey(path);

    /// <summary>Replaces the book with saved entries; the first entry is the most recent, as <see cref="Snapshot"/> writes them.</summary>
    public void Load(IEnumerable<SplitDocumentState> entries)
    {
        _files.Clear();
        LastLayout = SplitLayout.Default;
        _clock = 0;
        var list = entries.Where(entry => entry is { Path.Length: > 0, Layout: not null }).ToList();
        for (int index = list.Count - 1; index >= 0; index--)
        {
            var entry = list[index] with { Layout = list[index].Layout.Normalize() };
            if (entry.Path == LastLayoutKey) LastLayout = entry.Layout;
            else _files[entry.Path] = (entry, ++_clock);
        }
        Trim();
    }

    public void Clear() => Load([]);

    /// <summary>Whether <paramref name="path"/> opens split: its own choice, else whether every XAML file should.</summary>
    public bool IsSplit(string path, bool splitEveryFile) => _files.TryGetValue(path, out var known) ? known.State.IsSplit : splitEveryFile;

    public SplitLayout LayoutFor(string path) => _files.TryGetValue(path, out var known) ? known.State.Layout : LastLayout;

    /// <summary>The file's state as a tab should show it.</summary>
    public SplitDocumentState StateFor(string path, bool splitEveryFile) => new(path, IsSplit(path, splitEveryFile), LayoutFor(path));

    /// <summary>Records a split turned on or off. Returns false when nothing changed, so there is nothing to save.</summary>
    public bool SetSplit(string path, bool isSplit)
    {
        if (string.IsNullOrEmpty(path) || path == LastLayoutKey) return false;
        var layout = LayoutFor(path);
        if (_files.TryGetValue(path, out var known) && known.State.IsSplit == isSplit) return false;
        Put(new(path, isSplit, layout));
        return true;
    }

    /// <summary>
    /// Records a file's new layout, which also becomes the layout files without their own take. <paramref name="isSplit"/>
    /// is whether the tab shows the split now: a file split only because every file is pins that choice here.
    /// </summary>
    public bool SetLayout(string path, bool isSplit, SplitLayout layout)
    {
        if (string.IsNullOrEmpty(path) || path == LastLayoutKey) return false;
        layout = layout.Normalize();
        bool known = _files.TryGetValue(path, out var entry);
        bool changed = !known || entry.State.Layout != layout || entry.State.IsSplit != isSplit;
        // Folding a side away is a choice for this file, not a way every new file should open.
        var remembered = layout with { Collapsed = SplitSide.None };
        changed |= LastLayout != remembered;
        LastLayout = remembered;
        Put(new(path, isSplit, layout));
        return changed;
    }

    /// <summary>The entries to save, most recent first, with the last layout chosen at the end.</summary>
    public IReadOnlyList<SplitDocumentState> Snapshot() =>
        [.. _files.Values.OrderByDescending(entry => entry.Touched).Select(entry => entry.State), new(LastLayoutKey, false, LastLayout)];

    private void Put(SplitDocumentState state)
    {
        _files[state.Path] = (state, ++_clock);
        Trim();
    }

    private void Trim()
    {
        if (_files.Count <= MaximumFiles) return;
        foreach (var stale in _files.OrderBy(entry => entry.Value.Touched).Take(_files.Count - MaximumFiles).Select(entry => entry.Key).ToArray())
            _files.Remove(stale);
    }
}
