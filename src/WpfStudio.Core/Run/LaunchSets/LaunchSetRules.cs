namespace WpfStudio.Core.Run.LaunchSets;

/// <summary>
/// The rules of launch sets that do not depend on the user interface: how entries map to the workspace's projects, what
/// makes a set unable to start, and how entries are reordered.
/// </summary>
public static class LaunchSetRules
{
    /// <summary>
    /// How many programs the bundled debugger debugs at once. The debugger pane drives one debug adapter session, so a set may
    /// start at most this many projects with the debugger.
    /// </summary>
    public const int DebuggerSessions = 1;

    /// <summary>The entry's project path as kept on disk: relative to <paramref name="workspaceDirectory"/>, with forward slashes.</summary>
    public static string ToRelative(string workspaceDirectory, string projectPath) =>
        Path.GetRelativePath(Path.GetFullPath(workspaceDirectory), Path.GetFullPath(projectPath)).Replace('\\', '/');

    /// <summary>The full path of an entry's project, whichever separator it was written with.</summary>
    public static string ToFull(string workspaceDirectory, string relativePath) =>
        Path.GetFullPath(Path.Combine(Path.GetFullPath(workspaceDirectory), relativePath.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>
    /// The rows of <paramref name="set"/> for the workspace: its entries in their order, each marked missing when the workspace
    /// no longer has that runnable project, then every runnable project the set does not list yet, set to
    /// <see cref="LaunchAction.None"/>. An entry listed twice keeps its first place. With no set, every project is listed.
    /// </summary>
    public static IReadOnlyList<LaunchSetItem> Resolve(LaunchSet? set, string workspaceDirectory, IEnumerable<string> runnableProjects)
    {
        var runnable = runnableProjects.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var present = runnable.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<LaunchSetItem>();
        foreach (var entry in set?.Entries ?? [])
        {
            if (string.IsNullOrWhiteSpace(entry.Project)) continue;
            string path;
            try
            {
                path = ToFull(workspaceDirectory, entry.Project);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }
            if (!seen.Add(path)) continue;
            items.Add(new(entry with { Project = ToRelative(workspaceDirectory, path) }, path, !present.Contains(path)));
        }
        foreach (var path in runnable.Where(path => !seen.Contains(path)))
            items.Add(new(new(ToRelative(workspaceDirectory, path)), path, false));
        return items;
    }

    /// <summary>The set kept on disk for <paramref name="items"/>, in their order.</summary>
    public static LaunchSet ToSet(string name, IEnumerable<LaunchSetItem> items) => new(name.Trim(), items.Select(item => item.Entry).ToArray());

    /// <summary>
    /// Why the set cannot start as it is, one sentence each; empty when it can. A set must start something, may not start a
    /// project that is missing, and may start no more projects with the debugger than the debugger can debug at once.
    /// </summary>
    public static IReadOnlyList<string> Validate(IReadOnlyList<LaunchSetItem> items, int debuggerSessions = DebuggerSessions)
    {
        var problems = new List<string>();
        if (!items.Any(item => item.Starts)) problems.Add("Set at least one project to Start or Start without debugging.");
        foreach (var missing in items.Where(item => item.Starts && item.IsMissing))
            problems.Add($"{missing.Name} is no longer a project this solution can run. Set it to None or remove it.");
        var debugged = items.Where(item => item.Entry.Action == LaunchAction.Start).Select(item => item.Name).ToArray();
        if (debugged.Length > debuggerSessions)
            problems.Add($"Only {(debuggerSessions == 1 ? "one project" : $"{debuggerSessions} projects")} can start with the debugger, because it debugs " +
                $"{(debuggerSessions == 1 ? "one program" : $"{debuggerSessions} programs")} at a time. {Join(debugged)} are set to Start: set the others to Start without debugging.");
        return problems;
    }

    /// <summary>The entries Run (or Debug, when <paramref name="debug"/>) starts, in order, and the one it debugs, if any.</summary>
    public static (IReadOnlyList<LaunchSetItem> Started, LaunchSetItem? Debugged) Plan(IReadOnlyList<LaunchSetItem> items, bool debug)
    {
        var started = items.Where(item => item.Starts && !item.IsMissing).ToArray();
        return (started, debug ? started.FirstOrDefault(item => item.Entry.Action == LaunchAction.Start) : null);
    }

    /// <summary>Moves the item at <paramref name="index"/> by <paramref name="offset"/> places; false when it would leave the list.</summary>
    public static bool Move<T>(IList<T> items, int index, int offset)
    {
        var target = index + offset;
        if (index < 0 || index >= items.Count || target < 0 || target >= items.Count || offset == 0) return false;
        var item = items[index];
        items.RemoveAt(index);
        items.Insert(target, item);
        return true;
    }

    /// <summary>A name for a set nobody named: the projects it starts, as "Api + Client".</summary>
    public static string SuggestName(IEnumerable<LaunchSetItem> items)
    {
        var names = items.Where(item => item.Starts).Select(item => item.Name).ToArray();
        return names.Length == 0 ? "Several projects" : string.Join(" + ", names);
    }

    /// <summary>"A", "A and B", "A, B and C".</summary>
    public static string Join(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };
}
