using Microsoft.VisualStudio.Shell.TableManager;

namespace WpfStudio.Extensions.Host.Tables;

/// <summary>
/// A table with its sources.
/// </summary>
/// <param name="identifier">The table's name.</param>
/// <param name="watch">Shows what a source has until the result is disposed of. Null when the table isn't shown.</param>
internal sealed class TableManager(string identifier, Func<ITableDataSource, IDisposable>? watch) : ITableManager
{
    private readonly Lock _gate = new();
    private readonly List<TableSource> _sources = [];

    /// <inheritdoc/>
    public event EventHandler? SourcesChanged;

    /// <inheritdoc/>
    public string Identifier => identifier;

    /// <inheritdoc/>
    public IReadOnlyList<ITableDataSource> Sources
    {
        get
        {
            lock (_gate)
            {
                return [.. _sources.Select(entry => entry.Source)];
            }
        }
    }

    /// <inheritdoc/>
    public bool AddSource(ITableDataSource source, params string[] columns) => AddSource(source, (IReadOnlyCollection<string>)columns);

    /// <inheritdoc/>
    public bool AddSource(ITableDataSource source, IReadOnlyCollection<string> columns)
    {
        lock (_gate)
        {
            if (_sources.Exists(entry => entry.Source == source))
            {
                return false;
            }

            _sources.Add(new TableSource(source, [.. columns]));
        }

        // A source may add entries while it is being watched for the first time, and ask the table something for that.
        Keep(source, watch?.Invoke(source));
        SourcesChanged?.Invoke(this, EventArgs.Empty);

        return true;
    }

    /// <inheritdoc/>
    public bool RemoveSource(ITableDataSource source)
    {
        TableSource? removed;
        lock (_gate)
        {
            removed = _sources.Find(entry => entry.Source == source);
            if (removed is null)
            {
                return false;
            }

            _sources.Remove(removed);
        }

        removed.Watch?.Dispose();
        SourcesChanged?.Invoke(this, EventArgs.Empty);

        return true;
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> GetColumnsForSources(IEnumerable<ITableDataSource> sources)
    {
        var asked = sources.ToHashSet();
        lock (_gate)
        {
            return
            [
                .. _sources
                    .Where(entry => asked.Contains(entry.Source))
                    .SelectMany(entry => entry.Columns)
                    .Distinct()
            ];
        }
    }

    private void Keep(ITableDataSource source, IDisposable? watched)
    {
        lock (_gate)
        {
            if (_sources.Find(entry => entry.Source == source) is { } entry)
            {
                entry.Watch = watched;

                return;
            }
        }

        watched?.Dispose();
    }

    private sealed record TableSource(ITableDataSource Source, IReadOnlyList<string> Columns)
    {
        public IDisposable? Watch { get; set; }
    }
}
