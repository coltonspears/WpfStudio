using System.IO;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Watches files and folders for extensions.
/// </summary>
public sealed class FileChangeService : IVsFileChangeEx, IDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<uint, FileSystemWatcher> _watchers = [];
    private uint _last;

    /// <inheritdoc/>
    public int AdviseFileChange(string pszMkDocument, uint grfFilter, IVsFileChangeEvents pFCE, out uint pvsCookie)
    {
        var folder = Path.GetDirectoryName(pszMkDocument);

        return Watch(folder, Path.GetFileName(pszMkDocument), SearchOption.TopDirectoryOnly, change => pFCE.FilesChanged(1, [change.FullPath], [KindOf(change)]), out pvsCookie);
    }

    /// <inheritdoc/>
    public int UnadviseFileChange(uint vscookie)
    {
        lock (_gate)
        {
            if (!_watchers.Remove(vscookie, out var watcher))
            {
                return VSConstants.E_INVALIDARG;
            }

            watcher.Dispose();
        }

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SyncFile(string pszMkDocument) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int IgnoreFile(uint vscookie, string pszMkDocument, int fIgnore)
    {
        lock (_gate)
        {
            if (_watchers.TryGetValue(vscookie, out var watcher))
            {
                watcher.EnableRaisingEvents = fIgnore == 0;
            }
        }

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int AdviseDirChange(string pszDir, int fWatchSubDir, IVsFileChangeEvents pFCE, out uint pvsCookie) =>
        Watch(pszDir, "*", fWatchSubDir == 0 ? SearchOption.TopDirectoryOnly : SearchOption.AllDirectories, _ => pFCE.DirectoryChanged(pszDir), out pvsCookie);

    /// <inheritdoc/>
    public int UnadviseDirChange(uint vscookie) => UnadviseFileChange(vscookie);

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var watcher in _watchers.Values)
            {
                watcher.Dispose();
            }

            _watchers.Clear();
        }
    }

    private static uint KindOf(FileSystemEventArgs change) => (uint)(change.ChangeType switch
    {
        WatcherChangeTypes.Created      => _VSFILECHANGEFLAGS.VSFILECHG_Add,
        WatcherChangeTypes.Deleted      => _VSFILECHANGEFLAGS.VSFILECHG_Del,
        _                               => _VSFILECHANGEFLAGS.VSFILECHG_Time
    });

    private int Watch(string? folder, string filter, SearchOption depth, Action<FileSystemEventArgs> changed, out uint cookie)
    {
        cookie = 0;
        if (!Directory.Exists(folder))
        {
            return VSConstants.E_INVALIDARG;
        }

        var watcher = new FileSystemWatcher(folder, filter) { IncludeSubdirectories = depth == SearchOption.AllDirectories };
        // Extensions expect the news on the UI thread.
        void Tell(object sender, FileSystemEventArgs change) => ThreadHelper.Generic.BeginInvoke(() => changed(change));
        watcher.Changed += Tell;
        watcher.Created += Tell;
        watcher.Deleted += Tell;
        watcher.Renamed += Tell;
        watcher.EnableRaisingEvents = true;
        lock (_gate)
        {
            _last++;
            cookie = _last;
            _watchers[cookie] = watcher;
        }

        return VSConstants.S_OK;
    }
}
