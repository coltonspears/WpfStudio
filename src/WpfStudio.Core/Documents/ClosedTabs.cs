namespace WpfStudio.Core.Documents;

/// <summary>A tab as it was when it was closed: where its caret was, how far it was scrolled, and whether it was pinned.</summary>
public sealed record ClosedTab(string Path, int CaretOffset, double VerticalOffset = 0, bool WasPinned = false);

/// <summary>
/// The tabs closed last, newest first, for "Reopen closed tab". A file closed twice is remembered once, as it was the last time; a
/// file that is open again is skipped, so each reopen brings back a tab that is not there.
/// </summary>
public sealed class ClosedTabStack(int capacity = ClosedTabStack.DefaultCapacity)
{
    public const int DefaultCapacity = 20;
    private readonly List<ClosedTab> _tabs = [];

    public int Count => _tabs.Count;
    public IReadOnlyList<ClosedTab> Items => _tabs;

    public void Push(ClosedTab tab)
    {
        _tabs.RemoveAll(closed => SamePath(closed.Path, tab.Path));
        _tabs.Insert(0, tab);
        if (_tabs.Count > capacity) _tabs.RemoveRange(capacity, _tabs.Count - capacity);
    }

    /// <summary>The newest closed tab whose file is not open and still exists; it and any newer ones skipped are forgotten. Null when there is none.</summary>
    public ClosedTab? Pop(Func<string, bool> isOpen, Func<string, bool> exists)
    {
        while (_tabs.Count > 0)
        {
            var tab = _tabs[0];
            _tabs.RemoveAt(0);
            if (!isOpen(tab.Path) && exists(tab.Path)) return tab;
        }
        return null;
    }

    public void Clear() => _tabs.Clear();

    private static bool SamePath(string first, string second) => first.Equals(second, StringComparison.OrdinalIgnoreCase);
}
