namespace WpfStudio.Core.Text.ClipboardHistory;

/// <summary>How a copy was taken, which decides how it pastes again.</summary>
public enum ClipboardHistoryShape
{
    /// <summary>A selection: it replaces the selection, or goes in at the caret.</summary>
    Text,
    /// <summary>A whole line copied with nothing selected: it goes in above the caret's line, as Ctrl+V does with it.</summary>
    WholeLine,
    /// <summary>A column (Alt+drag) selection: each line goes in at the caret's column on successive lines.</summary>
    Rectangular,
}

/// <summary>
/// One remembered copy. <paramref name="SourcePath"/> is the file it was copied from, when it came from an editor.
/// <paramref name="IsFromClipboard"/> marks the system clipboard's own text, which the picker shows first and which is
/// not part of the history until it is pasted from there.
/// </summary>
public sealed record ClipboardHistoryEntry(string Text, DateTimeOffset Time, string? SourcePath = null, ClipboardHistoryShape Shape = ClipboardHistoryShape.Text, bool IsFromClipboard = false);

/// <summary>
/// The copies made in WpfStudio's editors, newest first. It is bounded in count and in the size of one entry, and it
/// lives in memory only: clipboards hold passwords and keys, so nothing here is ever written to disk.
/// A copy of text that is already listed moves that entry to the front instead of listing it twice.
/// </summary>
public sealed class ClipboardHistoryStore(int capacity = ClipboardHistoryStore.DefaultCapacity, int maxLength = ClipboardHistoryStore.DefaultMaxLength)
{
    public const int DefaultCapacity = 30;
    /// <summary>One mebibyte of characters. A larger copy stays on the clipboard but is not kept here.</summary>
    public const int DefaultMaxLength = 1024 * 1024;
    private readonly List<ClipboardHistoryEntry> _entries = [];
    private readonly Lock _gate = new();

    public int Capacity { get; } = Math.Max(1, capacity);
    public int MaxLength { get; } = Math.Max(1, maxLength);

    /// <summary>A snapshot, newest first.</summary>
    public IReadOnlyList<ClipboardHistoryEntry> Entries
    {
        get
        {
            lock (_gate) return [.. _entries];
        }
    }

    public int Count
    {
        get
        {
            lock (_gate) return _entries.Count;
        }
    }

    /// <summary>Keeps a copy at the front. False, changing nothing, when it is empty or longer than <see cref="MaxLength"/>.</summary>
    public bool Add(ClipboardHistoryEntry entry)
    {
        if (!Accepts(entry.Text)) return false;
        entry = entry with { IsFromClipboard = false };
        lock (_gate)
        {
            var same = _entries.FindIndex(existing => string.Equals(existing.Text, entry.Text, StringComparison.Ordinal));
            if (same >= 0) _entries.RemoveAt(same);
            _entries.Insert(0, entry);
            if (_entries.Count > Capacity) _entries.RemoveRange(Capacity, _entries.Count - Capacity);
        }
        return true;
    }

    /// <summary>Whether a text of this length can be kept.</summary>
    public bool Accepts(string text) => text.Length > 0 && text.Length <= MaxLength;

    /// <summary>
    /// Puts a pasted entry at the front, keeping where it was copied from and how. An entry the history does not hold
    /// (the system clipboard's text) is added. The time stays the time of the copy.
    /// </summary>
    public bool MoveToFront(ClipboardHistoryEntry entry) => Add(entry);

    /// <summary>Forgets the entry with this text. False when there is none.</summary>
    public bool Remove(ClipboardHistoryEntry entry)
    {
        lock (_gate) return _entries.RemoveAll(existing => string.Equals(existing.Text, entry.Text, StringComparison.Ordinal)) > 0;
    }

    public void Clear()
    {
        lock (_gate) _entries.Clear();
    }

    /// <summary>
    /// What the picker lists: the history, with the system clipboard's text first when it is text the history does not
    /// hold (copied in another application, or before WpfStudio started). Text too large to keep is left out.
    /// </summary>
    public IReadOnlyList<ClipboardHistoryEntry> WithClipboard(string? clipboardText, DateTimeOffset now)
    {
        var entries = Entries;
        if (clipboardText is null || !Accepts(clipboardText) || entries.Any(entry => string.Equals(entry.Text, clipboardText, StringComparison.Ordinal))) return entries;
        return [new ClipboardHistoryEntry(clipboardText, now, IsFromClipboard: true), .. entries];
    }
}
