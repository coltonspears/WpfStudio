namespace WpfStudio.Core.Debugging.DebugThreads;

public enum DebugThreadsGroupBy { None, Activity, TopFrame, WholeStack }

/// <summary>Threads that share what they are doing, their top frame or their whole stack.</summary>
/// <param name="Title">Empty for the one group of <see cref="DebugThreadsGroupBy.None"/>.</param>
public sealed record DebugThreadsGroup(string Title, IReadOnlyList<DebugThreadsInfo> Threads);

/// <summary>Analyses a snapshot, then filters and groups its threads for the list.</summary>
public static class DebugThreadsGrouping
{
    /// <summary>Decides each thread's kind and activity. <paramref name="solutionDirectory"/> is the folder whose source counts as the solution's own; null counts any source.</summary>
    public static IReadOnlyList<DebugThreadsInfo> Analyze(DebugThreadsSnapshot snapshot, string? solutionDirectory) =>
        [.. snapshot.Threads.Select(thread => Analyze(thread, solutionDirectory))];

    public static DebugThreadsInfo Analyze(DebugThreadsThread thread, string? solutionDirectory)
    {
        var frames = thread.Frames;
        var top = -1;
        for (var index = 0; index < frames.Count && top < 0; index++) if (frames[index].HasSource) top = index;
        if (top < 0 && frames.Count > 0) top = 0;
        var root = solutionDirectory is null ? null : Folder(solutionDirectory);
        var ownCode = frames.Any(frame => frame.HasSource && (root is null || Folder(frame.Path!).StartsWith(root, StringComparison.OrdinalIgnoreCase)));
        return new(thread, DebugThreadsKinds.Decide(thread), DebugThreadsRules.Decide(frames), top, ownCode);
    }

    /// <summary>
    /// True when every word of <paramref name="filter"/> is found in the thread's id, name, kind, activity or one of its frames.
    /// <paramref name="hideForeign"/> leaves out threads with no code of the solution.
    /// </summary>
    public static bool Matches(DebugThreadsInfo thread, string filter, bool hideForeign)
    {
        if (hideForeign && !thread.HasSolutionCode) return false;
        var words = filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.All(word => thread.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) == word
            || thread.Thread.Name.Contains(word, StringComparison.OrdinalIgnoreCase) || thread.KindText.Contains(word, StringComparison.OrdinalIgnoreCase)
            || thread.Hint.Text.Contains(word, StringComparison.OrdinalIgnoreCase)
            || thread.Thread.Frames.Any(frame => frame.Name.Contains(word, StringComparison.OrdinalIgnoreCase) || (frame.Path ?? "").Contains(word, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>The groups, largest first; threads keep the debugger's order inside a group, and groups of the same size keep the order they first appear in.</summary>
    public static IReadOnlyList<DebugThreadsGroup> Group(IEnumerable<DebugThreadsInfo> threads, DebugThreadsGroupBy by)
    {
        var list = threads.ToList();
        if (by == DebugThreadsGroupBy.None) return list.Count == 0 ? [] : [new DebugThreadsGroup("", list)];
        return [.. list.GroupBy(thread => Key(thread, by), StringComparer.Ordinal)
            .Select((group, order) => (Group: new DebugThreadsGroup(Title(group.First(), by), [.. group]), Order: order))
            .OrderByDescending(pair => pair.Group.Threads.Count).ThenBy(pair => pair.Order).Select(pair => pair.Group)];
    }

    private static string Key(DebugThreadsInfo thread, DebugThreadsGroupBy by) => by switch
    {
        DebugThreadsGroupBy.Activity => thread.Hint.Activity.ToString(),
        DebugThreadsGroupBy.TopFrame => thread.TopFrame is { } top ? FrameKey(top) : "",
        _ => string.Join("\n", thread.Thread.Frames.Select(FrameKey)),
    };

    private static string Title(DebugThreadsInfo thread, DebugThreadsGroupBy by) => by switch
    {
        DebugThreadsGroupBy.Activity => Capitalize(thread.Hint.Text),
        DebugThreadsGroupBy.TopFrame => thread.TopFrameText,
        _ => thread.Thread.Frames.Count == 0 ? "No frames" : $"Same stack of {thread.Thread.Frames.Count} frames, ending in {thread.TopFrameText}",
    };

    internal static string FrameKey(DebugThreadsFrame frame) => frame.Name + "\u0001" + frame.Path + "\u0001" + frame.Line.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>A folder or file path with forward slashes and a trailing slash, so a folder only matches whole folder names.</summary>
    private static string Folder(string path)
    {
        var normalized = path.Replace('\\', '/').TrimEnd('/');
        return normalized + "/";
    }
}
