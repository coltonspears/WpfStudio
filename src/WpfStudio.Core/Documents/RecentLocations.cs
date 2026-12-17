namespace WpfStudio.Core.Documents;

/// <summary>A place one edited, or jumped away from, in a file.</summary>
public sealed record RecentLocation(string Path, int Offset, bool IsEdit);

/// <summary>One change to a text: <see cref="Removed"/> characters at <see cref="Start"/> replaced by <see cref="Inserted"/> others.</summary>
public readonly record struct TextChange(int Start, int Removed, int Inserted)
{
    /// <summary>
    /// The smallest single change that turns <paramref name="before"/> into <paramref name="after"/>. Typing makes one change at a
    /// time, for which this is exact up to where a character typed beside the same character is put.
    /// </summary>
    public static TextChange Between(string before, string after)
    {
        int prefix = before.AsSpan().CommonPrefixLength(after.AsSpan());
        int suffix = 0, limit = Math.Min(before.Length, after.Length) - prefix;
        while (suffix < limit && before[before.Length - 1 - suffix] == after[after.Length - 1 - suffix]) suffix++;
        return new(prefix, before.Length - suffix - prefix, after.Length - suffix - prefix);
    }
}

/// <summary>
/// The last places one edited or jumped away from, newest first, across files: "Recent locations". A new place within a few lines
/// of one already listed in the same file replaces it, so a paragraph of typing is one entry. Edits move the places after them.
/// </summary>
public sealed class RecentLocations(int capacity = RecentLocations.DefaultCapacity)
{
    public const int DefaultCapacity = 30;
    /// <summary>A place this many lines or fewer from a listed one in the same file is the same place.</summary>
    public const int NearbyLines = 3;
    private readonly List<RecentLocation> _items = [];

    public IReadOnlyList<RecentLocation> Items => _items;
    public event Action? Changed;

    /// <summary>Records a place in <paramref name="text"/>, the file's text now, which says how far apart two places of it are.</summary>
    public void Record(string path, int offset, string text, bool isEdit)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        int near = _items.FindIndex(item => SamePath(item.Path, path) && LinesBetween(text, item.Offset, offset) <= NearbyLines);
        // Jumping away from where one was editing keeps it a place one edited.
        if (near >= 0) { isEdit |= _items[near].IsEdit; _items.RemoveAt(near); }
        _items.Insert(0, new(path, offset, isEdit));
        if (_items.Count > capacity) _items.RemoveRange(capacity, _items.Count - capacity);
        Changed?.Invoke();
    }

    /// <summary>Moves the places in <paramref name="path"/> after a change; those in removed text go to where it was.</summary>
    public void Shift(string path, TextChange change)
    {
        if (change.Removed == 0 && change.Inserted == 0) return;
        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            if (!SamePath(item.Path, path) || item.Offset <= change.Start) continue;
            int offset = item.Offset >= change.Start + change.Removed ? item.Offset - change.Removed + change.Inserted : change.Start;
            _items[i] = item with { Offset = offset };
        }
    }

    /// <summary>Forgets the places in a file that is gone.</summary>
    public void Forget(string path)
    {
        if (_items.RemoveAll(item => SamePath(item.Path, path)) > 0) Changed?.Invoke();
    }

    public void Clear() { _items.Clear(); Changed?.Invoke(); }

    /// <summary>How many line breaks are between two offsets, counting no further than one more than <see cref="NearbyLines"/>.</summary>
    private static int LinesBetween(string text, int first, int second)
    {
        int start = Math.Clamp(Math.Min(first, second), 0, text.Length), end = Math.Clamp(Math.Max(first, second), 0, text.Length);
        var span = text.AsSpan(start, end - start);
        int lines = 0;
        for (int at; lines <= NearbyLines && (at = span.IndexOf('\n')) >= 0; span = span[(at + 1)..]) lines++;
        return lines;
    }

    private static bool SamePath(string first, string second) => first.Equals(second, StringComparison.OrdinalIgnoreCase);
}
