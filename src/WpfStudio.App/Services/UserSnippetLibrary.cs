using System.IO;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Services;

/// <summary>
/// Your snippets, from the repository's <c>.wpfstudio/snippets</c> and the data folder's <c>snippets</c>. Nothing is read at start-up:
/// the first read starts when a document opens, runs off the UI thread, and replaces <see cref="SnippetCatalog.User"/> when it is done.
/// The folders are watched while the library is in use, and a change reads them again after a short pause.
/// </summary>
public sealed class UserSnippetLibrary : IDisposable
{
    /// <summary>Saving a file raises several events; one read follows them.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(400);
    private readonly Func<string?> _workspaceFolder;
    private readonly IUiDispatcher _dispatcher;
    private readonly Action<string> _report;
    private readonly Timer _debounce;
    private readonly List<FileSystemWatcher> _watchers = [];
    private IReadOnlyList<(string Path, bool Recursive)> _watched = [];
    private IReadOnlyList<string> _extensionFolders = [];
    private HashSet<string> _reported = [];
    private CancellationTokenSource? _load;
    private int _generation;
    private bool _disposed;

    /// <param name="workspaceFolder">The folder of the open solution or project, or null; read on the UI thread.</param>
    /// <param name="report">Receives one line for each file or snippet skipped, on the UI thread.</param>
    public UserSnippetLibrary(string dataDirectory, Func<string?> workspaceFolder, IUiDispatcher dispatcher, Action<string> report)
    {
        PersonalFolder = UserSnippets.PersonalFolder(dataDirectory);
        _workspaceFolder = workspaceFolder; _dispatcher = dispatcher; _report = report;
        _debounce = new Timer(_ => _dispatcher.Post(() => _ = ReloadAsync()), null, Timeout.Infinite, Timeout.Infinite);
    }

    public string PersonalFolder { get; }
    public string? RepositoryFolder => UserSnippets.RepositoryFolderFor(_workspaceFolder());
    /// <summary>Whether a read has started; until then the folders are neither read nor watched.</summary>
    public bool IsStarted { get; private set; }

    /// <summary>
    /// Says where extensions have snippets. Yours come before them.
    /// </summary>
    /// <param name="folders">The folders, of every extension that runs.</param>
    public void SetExtensionFolders(IReadOnlyList<string> folders)
    {
        if (_extensionFolders.SequenceEqual(folders))
        {
            return;
        }

        _extensionFolders = folders;
        WorkspaceChanged();
    }

    /// <summary>Starts the first read; later calls do nothing.</summary>
    public void EnsureStarted() { if (!IsStarted) _ = ReloadAsync(); }

    /// <summary>The workspace changed: its snippets replace the last one's, if snippets are in use yet.</summary>
    public void WorkspaceChanged() { if (IsStarted) _ = ReloadAsync(); }

    /// <summary>
    /// Reads both folders again; call it on the UI thread. Null when the library was disposed or a later read superseded this one.
    /// A problem already reported by the read before is not reported again, unless <paramref name="reportAll"/> asks for every one.
    /// </summary>
    public async Task<UserSnippetLoad?> ReloadAsync(bool reportAll = false)
    {
        if (_disposed) return null;
        IsStarted = true;
        _load?.Cancel();
        var cancellation = _load = new CancellationTokenSource();
        var generation = ++_generation;
        List<UserSnippetFolder> folders = [new(PersonalFolder, SnippetSource.Personal), .. _extensionFolders.Select(folder => new UserSnippetFolder(folder, SnippetSource.Extension))];
        if (RepositoryFolder is { } repository) folders.Add(new(repository, SnippetSource.Repository));
        UserSnippetLoad load;
        try
        {
            load = await Task.Run(() =>
            {
                Watch(folders);
                return UserSnippets.Load(folders, cancellation.Token);
            }, cancellation.Token);
        }
        catch (OperationCanceledException) { return null; }
        // Reading is best effort: a folder that cannot be read leaves the snippets as they were and says why.
        catch (Exception exception) { if (generation == _generation) _report("Snippets: " + exception.Message); return null; }
        if (_disposed || generation != _generation) return null;
        SnippetCatalog.User = load.Snippets;
        var reported = load.Problems.ToHashSet(StringComparer.Ordinal);
        foreach (var problem in load.Problems.Where(problem => reportAll || !_reported.Contains(problem))) _report(problem);
        _reported = reported;
        return load;
    }

    /// <summary>
    /// Watches each folder that exists, with its subfolders. For one that does not exist yet, its nearest existing parent is watched
    /// for new folders only, so that creating <c>.wpfstudio/snippets</c> is noticed too.
    /// </summary>
    private void Watch(IEnumerable<UserSnippetFolder> folders)
    {
        var targets = folders.Select(folder => Target(folder.Path)).OfType<(string Path, bool Recursive)>().Distinct().ToArray();
        lock (_watchers)
        {
            if (_disposed || targets.SequenceEqual(_watched)) return;
            foreach (var watcher in _watchers) watcher.Dispose();
            _watchers.Clear();
            _watched = targets;
            foreach (var (path, recursive) in targets)
            {
                FileSystemWatcher? watcher = null;
                try
                {
                    watcher = new FileSystemWatcher(path)
                    {
                        IncludeSubdirectories = recursive,
                        NotifyFilter = recursive ? NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size : NotifyFilters.DirectoryName
                    };
                    watcher.Changed += Changed; watcher.Created += Changed; watcher.Deleted += Changed; watcher.Renamed += Changed;
                    watcher.Error += (_, _) => Schedule();
                    watcher.EnableRaisingEvents = true;
                    _watchers.Add(watcher);
                    watcher = null;
                }
                catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException) { }
                finally { watcher?.Dispose(); }
            }
        }
    }

    private static (string Path, bool Recursive)? Target(string folder)
    {
        if (Directory.Exists(folder)) return (folder, true);
        // Two levels up at most: .wpfstudio and the workspace folder, or the data folder.
        var parent = Path.GetDirectoryName(folder);
        for (var level = 0; level < 2 && parent is not null; level++, parent = Path.GetDirectoryName(parent))
            if (Directory.Exists(parent)) return (parent, false);
        return null;
    }

    private void Changed(object sender, FileSystemEventArgs e)
    {
        // A parent watched for the snippets folder to appear reports every folder made beside it; only the folders on the way count.
        if (sender is FileSystemWatcher { IncludeSubdirectories: false } && e.Name is not (".wpfstudio" or "snippets")) return;
        // Inside the snippets folder, a file of another kind that appears or is written changes nothing. A folder does, whatever its
        // name (moving in "CSharp.v1" raises one event for the folder and none for its files), and so does anything removed or
        // renamed, which can no longer be told apart from a folder of snippets.
        if (sender is FileSystemWatcher { IncludeSubdirectories: true } && e.ChangeType is WatcherChangeTypes.Created or WatcherChangeTypes.Changed
            && Path.HasExtension(e.FullPath) && !UserSnippets.IsSnippetFile(e.FullPath) && !Directory.Exists(e.FullPath)) return;
        Schedule();
    }

    private void Schedule()
    {
        if (_disposed) return;
        try { _debounce.Change(Pause, Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _load?.Cancel();
        _debounce.Dispose();
        lock (_watchers)
        {
            foreach (var watcher in _watchers) watcher.Dispose();
            _watchers.Clear();
        }
    }
}
