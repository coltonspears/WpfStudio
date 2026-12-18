namespace WpfStudio.Core.Session;

/// <summary>
/// The decisions behind reopening a workspace's tabs, kept apart from the shell so they can be tested anywhere: which tabs are kept when
/// there are too many, which come back and in what order, where a caret goes in text that changed meanwhile, and what the status bar says.
/// </summary>
public static class SessionPlanner
{
    /// <summary>The most tabs a session keeps and reopens. Past this, reopening would cost more than finding the files again.</summary>
    public const int MaxTabs = 40;

    /// <summary>
    /// At most <paramref name="max"/> tabs, in their order: the active tab and pinned tabs first, then those in front most recently.
    /// </summary>
    public static IReadOnlyList<SessionTab> Trim(IReadOnlyList<SessionTab> tabs, int max = MaxTabs)
    {
        var unique = tabs.DistinctBy(tab => tab.Path, StringComparer.OrdinalIgnoreCase).ToList();
        if (unique.Count <= max) return unique;
        var kept = unique.OrderByDescending(tab => tab.IsActive).ThenByDescending(tab => tab.IsPinned).ThenByDescending(tab => tab.LastActive)
            .Take(max).ToHashSet();
        return unique.Where(kept.Contains).ToList();
    }

    /// <summary>
    /// The tabs of <paramref name="record"/> to reopen, without those whose files are gone, and the one to put in front: the tab that was
    /// active, or when its file is gone the one in front most recently.
    /// </summary>
    public static SessionRestorePlan Plan(SessionRecord? record, Func<string, bool> exists)
    {
        if (record is null || record.Tabs.Count == 0) return SessionRestorePlan.Empty;
        var tabs = Trim(record.Tabs);
        var present = new List<SessionTab>(tabs.Count);
        int missing = 0;
        foreach (var tab in tabs)
        {
            if (string.IsNullOrWhiteSpace(tab.Path) || !exists(tab.Path)) missing++;
            else present.Add(tab);
        }
        var active = present.FirstOrDefault(tab => tab.IsActive) ?? present.OrderByDescending(tab => tab.LastActive).FirstOrDefault();
        return new(present, active, missing);
    }

    /// <summary>The offset of a 1-based line and column, held inside the text: a line or column past the end goes to the end of the text or of that line.</summary>
    public static int OffsetOf(string text, int line, int column)
    {
        int start = 0;
        for (int current = 1; current < line; current++)
        {
            int next = text.IndexOf('\n', start);
            if (next < 0) return text.Length;
            start = next + 1;
        }
        int end = text.IndexOf('\n', start);
        if (end < 0) end = text.Length;
        if (end > start && text[end - 1] == '\r') end--;
        return Math.Clamp(start + Math.Max(0, column - 1), start, end);
    }

    /// <summary>Whether two lists of tabs name the same files, in any order.</summary>
    public static bool SameFiles(IEnumerable<string> first, IEnumerable<string> second) =>
        first.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(second);

    /// <summary>What the status bar says after a restore: "Reopened 7 tabs; 2 files no longer exist".</summary>
    public static string Message(int reopened, int missing)
    {
        string gone = missing == 1 ? "1 file no longer exists" : $"{missing} files no longer exist";
        if (reopened == 0) return missing == 0 ? "No saved tabs to reopen" : "No tabs reopened; " + gone;
        string tabs = reopened == 1 ? "Reopened 1 tab" : $"Reopened {reopened} tabs";
        return missing == 0 ? tabs : tabs + "; " + gone;
    }

    /// <summary>The question asked after a branch switch: "Switched to main. Reopen the 5 tabs you had here?"</summary>
    public static string Offer(string? branch, int tabs) =>
        $"Switched to {(branch is null ? "a detached HEAD" : branch)}. Reopen the {(tabs == 1 ? "tab" : tabs + " tabs")} you had {(branch is null ? "there" : "here")}?";

    /// <summary>
    /// Whether the command line asks for more than opening a workspace, such as a file, in which case the tabs of the last session would
    /// get in its way. Options and the value of <c>--updated-from</c> do not count, nor does a workspace file.
    /// </summary>
    public static bool AsksForMoreThanWorkspace(IReadOnlyList<string> arguments, Func<string, bool> isWorkspaceFile)
    {
        for (int i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (argument.StartsWith('-'))
            {
                if (argument.Equals(Updates.UpdateCommandLine.UpdatedFromOption, StringComparison.OrdinalIgnoreCase)) i++;
                continue;
            }
            if (argument.Length > 0 && !isWorkspaceFile(argument)) return true;
        }
        return false;
    }
}
