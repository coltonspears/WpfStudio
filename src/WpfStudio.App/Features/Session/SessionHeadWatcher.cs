using System.IO;

namespace WpfStudio.App.Features.Session;

/// <summary>
/// Tells when Git's <c>HEAD</c> file of the open workspace changes, which is what every checkout does, from the Git pane, a terminal
/// or another program. Git writes <c>HEAD.lock</c> and renames it over <c>HEAD</c>, so renames count as well as writes. The callback
/// comes on a thread-pool thread, possibly several times for one checkout.
/// </summary>
internal sealed class SessionHeadWatcher : IDisposable
{
    private readonly FileSystemWatcher? _watcher;

    private SessionHeadWatcher(FileSystemWatcher? watcher) => _watcher = watcher;

    /// <summary>A watcher of <paramref name="headFile"/>, or one that never reports when the folder cannot be watched (a network drive that refuses).</summary>
    public static SessionHeadWatcher Watch(string headFile, Action changed)
    {
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(Path.GetDirectoryName(headFile)!, Path.GetFileName(headFile))
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                IncludeSubdirectories = false,
            };
            watcher.Changed += (_, _) => changed();
            watcher.Created += (_, _) => changed();
            watcher.Renamed += (_, _) => changed();
            watcher.EnableRaisingEvents = true;
            return new(watcher);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            watcher?.Dispose();
            return new(null);
        }
    }

    public void Dispose() => _watcher?.Dispose();
}
