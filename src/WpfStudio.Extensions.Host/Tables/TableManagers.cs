using System.Collections.Concurrent;
using System.ComponentModel.Composition;
using System.ComponentModel.Composition.Hosting;
using System.ComponentModel.Composition.Primitives;
using Microsoft.VisualStudio.Shell.TableManager;
using WpfStudio.Extensibility.Ide.Problems;
using WpfStudio.Extensions.Host.Composition;

namespace WpfStudio.Extensions.Host.Tables;

/// <summary>
/// The tables that extensions put entries into. The Error List's appear in the Problems pane; WpfStudio has no others, so the rest are only kept.
/// </summary>
/// <param name="problems">The pane.</param>
/// <param name="troubles">Told when a source fails.</param>
internal sealed class TableManagers(IIdeProblems problems, ITroubles troubles) : ITableManagerProvider, IPartSource
{
    private readonly ConcurrentDictionary<string, TableManager> _tables = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public IEnumerable<ComposablePartCatalog> Catalogs => [];

    /// <inheritdoc/>
    public ITableManager GetTableManager(string identifier) => _tables.GetOrAdd(identifier, name => new TableManager(name, Watch(name)));

    /// <inheritdoc/>
    public void Add(CompositionBatch batch) => batch.AddExportedValue<ITableManagerProvider>(this);

    // What the real name is can't be read anywhere, and it is part of the extension's own code. So anything about errors counts.
    private Func<ITableDataSource, IDisposable>? Watch(string identifier) => identifier.Contains("Error", StringComparison.OrdinalIgnoreCase)
        ? source => new WatchedSource(source, problems, troubles)
        : null;
}
