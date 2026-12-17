using System.Text;

namespace WpfStudio.Core.History;

/// <summary>Why a version of a file was kept. Stored by name, so values can be added but not renamed.</summary>
public enum LocalHistoryReason
{
    /// <summary>The file as it was on disk when it was opened; the first of these is what the first save is compared with.</summary>
    Opened,
    Saved,
    /// <summary>The editor's text just before the disk version replaced it: Git, an agent or another tool changed the file, or the user reloaded it.</summary>
    BeforeExternalChange,
    /// <summary>The disk version that was loaded into the editor.</summary>
    Reloaded,
    /// <summary>Before an edit WpfStudio applied itself: a rename, quick fix, refactoring, format or designer edit.</summary>
    BeforeRefactor,
    /// <summary>The editor's text just before an older version was restored over it.</summary>
    BeforeRestore,
    /// <summary>Unsaved edits that were discarded when the tab or WpfStudio closed.</summary>
    BeforeDiscard,
    /// <summary>The last text of a file that was found deleted.</summary>
    Deleted,
    /// <summary>Unsaved text at the moment a label was put on the workspace.</summary>
    Label,
    /// <summary>A version another program wrote to disk while the editor held other text, kept as soon as WpfStudio noticed it.</summary>
    ChangedOnDisk,
}

/// <summary>
/// One kept version of one file. <paramref name="Path"/> is relative to the workspace folder, with forward slashes.
/// <paramref name="Added"/> and <paramref name="Removed"/> count lines against the version kept before it, and are
/// null for a file's first version. <paramref name="Encoding"/> is the encoding and byte order mark the file had, so a
/// file written again from this version gets the same bytes; null for UTF-8 without a mark, and for versions kept before it was recorded.
/// </summary>
public sealed record LocalHistoryEntry(string Id, string Path, DateTimeOffset Time, LocalHistoryReason Reason, long Size, string Hash,
    string? Label = null, int? Added = null, int? Removed = null, Encoding? Encoding = null);

/// <summary>A name the user gave to a moment, across the whole workspace: "before trying the new layout".</summary>
public sealed record LocalHistoryLabel(string Name, DateTimeOffset Time);

/// <summary>Everything kept for a workspace, newest first.</summary>
public sealed record LocalHistorySnapshot(IReadOnlyList<LocalHistoryEntry> Entries, IReadOnlyList<LocalHistoryLabel> Labels);

/// <summary>What a pruning pass removed, and how many bytes of versions remain on disk.</summary>
public sealed record LocalHistoryPruneResult(int EntriesRemoved, int ObjectsRemoved, long BytesKept);

/// <summary>
/// What a prune would remove: <paramref name="Versions"/> versions of <paramref name="Files"/> files, of which
/// <paramref name="DeletedFiles"/> are gone from disk and would have no version left.
/// </summary>
public sealed record LocalHistoryPruneForecast(int Versions, int Files, int DeletedFiles);

/// <summary>How much history is kept. Every limit is applied when pruning; the size limit of one file also when a version is offered.</summary>
public sealed record LocalHistoryLimits
{
    /// <summary>The choices offered for <see cref="RetentionDays"/>.</summary>
    public static IReadOnlyList<int> RetentionChoices { get; } = [7, 14, 30, 90];
    public const int DefaultRetentionDays = 30;

    public int RetentionDays { get; init; } = DefaultRetentionDays;
    public int MaxEntriesPerFile { get; init; } = 200;
    /// <summary>A larger file is not kept at all: its versions would crowd out everything else.</summary>
    public long MaxFileBytes { get; init; } = 2 * 1024 * 1024;
    /// <summary>The stored (compressed) size all versions of one workspace may take; the oldest go first.</summary>
    public long MaxWorkspaceBytes { get; init; } = 500L * 1024 * 1024;
}
