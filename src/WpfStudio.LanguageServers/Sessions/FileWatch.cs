using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// Tells a server of changes to files that it wants to follow.
/// </summary>
internal sealed class FileWatch : IDisposable
{
    private const int Created = 1;
    private const int Changed = 2;
    private const int Deleted = 3;

    private static readonly TimeSpan s_time = TimeSpan.FromMilliseconds(200);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, int> _changes = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyList<FilePattern> _patterns;
    private readonly string _root;
    private readonly ServerConnection _connection;
    private readonly FileSystemWatcher _watcher;
    private readonly Pause _pause;

    /// <summary>
    /// Begins to watch.
    /// </summary>
    /// <param name="patterns">The files to follow.</param>
    /// <param name="root">The folder they are in.</param>
    /// <param name="connection">The server.</param>
    /// <param name="ui">The thread that talks to it.</param>
    public FileWatch(IReadOnlyList<string> patterns, string root, ServerConnection connection, IUiContext ui)
    {
        _patterns = [.. patterns.Select(pattern => new FilePattern(pattern))];
        _root = root;
        _connection = connection;
        _pause = new Pause(ui, s_time, Tell);
        _watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true
        };
        _watcher.Created += (_, e) => Note(e.FullPath, Created);
        _watcher.Changed += (_, e) => Note(e.FullPath, Changed);
        _watcher.Deleted += (_, e) => Note(e.FullPath, Deleted);
        _watcher.Renamed += (_, e) =>
        {
            Note(e.OldFullPath, Deleted);
            Note(e.FullPath, Created);
        };
        _watcher.EnableRaisingEvents = true;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _watcher.Dispose();
        _pause.Dispose();
    }

    private void Note(string path, int change)
    {
        if (!_patterns.Any(pattern => pattern.Fits(Path.GetRelativePath(_root, path))))
        {
            return;
        }

        lock (_gate)
        {
            // A new file is written to right after it was made, and is still new then.
            _changes[path] = change == Changed && _changes.TryGetValue(path, out var before) ? before : change;
        }

        _pause.Restart();
    }

    private void Tell()
    {
        List<KeyValuePair<string, int>> changes;
        lock (_gate)
        {
            changes = [.. _changes];
            _changes.Clear();
        }

        if (changes.Count > 0)
        {
            _connection.Tell("workspace/didChangeWatchedFiles", new
            {
                Changes = changes.Select(change => new
                {
                    Uri = FileUri.Of(change.Key),
                    Type = change.Value
                })
            });
        }
    }
}
