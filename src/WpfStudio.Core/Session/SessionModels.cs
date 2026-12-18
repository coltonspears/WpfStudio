namespace WpfStudio.Core.Session;

/// <summary>
/// One tab of a saved session: its file, where its caret and scroll were, whether it was pinned or in front, and when it was last in
/// front (<see cref="LastActive"/> only orders tabs against each other, so the most recently used are kept when there are too many).
/// </summary>
/// <param name="VerticalOffset">How far the editor was scrolled, as the editor reports it, which is also how it is restored.</param>
public sealed record SessionTab(string Path, int CaretLine = 1, int CaretColumn = 1, double VerticalOffset = 0, bool IsPinned = false, bool IsActive = false, long LastActive = 0);

/// <summary>The tabs open in one workspace on one Git branch; <see cref="Branch"/> is null for the session of the workspace alone.</summary>
public sealed record SessionRecord(string Workspace, string? Branch, DateTimeOffset SavedAt, IReadOnlyList<SessionTab> Tabs);

/// <summary>The two choices of Settings › Files and saving › Tabs, kept in <c>session-settings.json</c> in the profile.</summary>
public sealed record SessionSettings(bool ReopenTabs = true, bool PerBranch = true);

/// <summary>What a restore will do: the tabs whose files still exist, in their order, the one to bring to the front, and how many files are gone.</summary>
public sealed record SessionRestorePlan(IReadOnlyList<SessionTab> Tabs, SessionTab? Active, int Missing)
{
    public static SessionRestorePlan Empty { get; } = new([], null, 0);
    /// <summary>Where <see cref="Active"/> is in <see cref="Tabs"/>, or -1.</summary>
    public int ActiveIndex => Active is null ? -1 : Tabs.ToList().IndexOf(Active);
}
