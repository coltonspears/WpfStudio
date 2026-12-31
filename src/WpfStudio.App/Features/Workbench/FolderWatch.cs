using System.IO;

namespace WpfStudio.App.Features.Workbench;

/// <summary>
/// Tells in which folders below a root files or folders came, went or were renamed. It waits for a short quiet, so that a build or a
/// branch switch is one report and not thousands.
/// </summary>
internal sealed class FolderWatch : IDisposable
{
    private const int QuietMilliseconds = 400;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _changed = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<IReadOnlyCollection<string>?> _report;
    private readonly Timer _timer;
    private readonly FileSystemWatcher? _watcher;
    // More happened at once than Windows could tell.
    private bool _lostTrack;

    /// <param name="report">Gets the folders, or null when any of them may have changed. Called on a thread of its own.</param>
    public FolderWatch(string root, Action<IReadOnlyCollection<string>?> report)
    {
        Root = root;
        _report = report;
        _timer = new(_ => Report());
        try
        {
            _watcher = new(root)
            {
                IncludeSubdirectories = true,
                InternalBufferSize = 64 * 1024,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
            };
            _watcher.Created += (_, change) => Note(change.FullPath);
            _watcher.Deleted += (_, change) => Note(change.FullPath);
            _watcher.Renamed += (_, change) =>
            {
                Note(change.OldFullPath);
                Note(change.FullPath);
            };
            _watcher.Error += (_, _) => Note(null);
            _watcher.EnableRaisingEvents = true;
        }
        // A folder on a server may not offer this. The tree is then as it was when each folder was opened.
        catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException)
        {
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    public string Root { get; }

    private void Note(string? path)
    {
        // Git writes there all the time, and the tree does not show it.
        if (path is not null && path.AsSpan(Root.Length).Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)) return;
        lock (_gate)
        {
            if (path is null) _lostTrack = true;
            else if (Path.GetDirectoryName(path) is { } folder) _changed.Add(folder);
            _timer.Change(QuietMilliseconds, Timeout.Infinite);
        }
    }

    private void Report()
    {
        IReadOnlyCollection<string>? folders;
        lock (_gate)
        {
            folders = _lostTrack ? null : [.. _changed];
            _lostTrack = false;
            _changed.Clear();
        }
        if (folders is null or { Count: > 0 }) _report(folders);
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        lock (_gate) _timer.Dispose();
    }
}
