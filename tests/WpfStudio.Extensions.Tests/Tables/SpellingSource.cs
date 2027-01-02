using Microsoft.VisualStudio.Shell.TableManager;

namespace WpfStudio.Extensions.Tests.Tables;

/// <summary>
/// A source for the Error List, as linters have one: a list of rows that it exchanges for a new one when it has checked again.
/// </summary>
internal sealed class SpellingSource : TableEntriesSnapshotFactoryBase, ITableDataSource
{
    private readonly List<ITableDataSink> _sinks = [];
    private SpellingRows _rows = new(0, []);

    /// <inheritdoc/>
    public string SourceTypeIdentifier => StandardTableDataSources.ErrorTableDataSource;

    /// <inheritdoc/>
    public string Identifier => "Spelling";

    /// <inheritdoc/>
    public string DisplayName => "Spelling";

    /// <inheritdoc/>
    public override int CurrentVersionNumber => _rows.VersionNumber;

    /// <inheritdoc/>
    public IDisposable Subscribe(ITableDataSink sink)
    {
        _sinks.Add(sink);
        sink.AddFactory(this);

        return new Subscription(() => _sinks.Remove(sink));
    }

    /// <inheritdoc/>
    public override ITableEntriesSnapshot GetCurrentSnapshot() => _rows;

    /// <summary>
    /// Shows other rows.
    /// </summary>
    /// <param name="words">The misspelled words.</param>
    public void Show(params IReadOnlyList<string> words)
    {
        _rows = new SpellingRows(_rows.VersionNumber + 1, words);
        foreach (var sink in _sinks)
        {
            sink.FactorySnapshotChanged(this);
        }
    }

    private sealed record Subscription(Action End) : IDisposable
    {
        public void Dispose() => End();
    }
}
