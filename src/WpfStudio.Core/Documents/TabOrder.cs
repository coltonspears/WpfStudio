namespace WpfStudio.Core.Documents;

/// <summary>Which tabs a close command closes. Pinned tabs are never among them: pinning a tab is asking to keep it.</summary>
public enum TabCloseKind { All, Others, ToTheRight, Saved }

/// <summary>The order of editor tabs and the ones a close command reaches, worked out apart from the controls that show them.</summary>
public static class TabOrder
{
    /// <summary>Pinned tabs first, then the others; each group keeps the order it had.</summary>
    public static IReadOnlyList<T> PinnedFirst<T>(IEnumerable<T> tabs, Func<T, bool> isPinned)
    {
        var list = tabs.ToList();
        return [.. list.Where(isPinned), .. list.Where(tab => !isPinned(tab))];
    }

    /// <summary>
    /// The tabs a close command closes, in the order shown. <paramref name="target"/> is the tab the command was given, the one whose
    /// menu was opened or the active one; Others and To the right need it. Pinned tabs and, for Saved, tabs with unsaved edits stay.
    /// </summary>
    public static IReadOnlyList<T> ToClose<T>(IReadOnlyList<T> shown, T? target, TabCloseKind kind, Func<T, bool> isPinned, Func<T, bool> isDirty) where T : class
    {
        IEnumerable<T> candidates = kind switch
        {
            TabCloseKind.All => shown,
            TabCloseKind.Others => target is null ? [] : shown.Where(tab => !ReferenceEquals(tab, target)),
            TabCloseKind.ToTheRight => target is null || IndexOf(shown, target) is var index && index < 0 ? [] : shown.Skip(index + 1),
            TabCloseKind.Saved => shown.Where(tab => !isDirty(tab)),
            _ => []
        };
        return candidates.Where(tab => !isPinned(tab)).ToArray();
    }

    private static int IndexOf<T>(IReadOnlyList<T> list, T item) where T : class
    {
        for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], item)) return i;
        return -1;
    }
}
