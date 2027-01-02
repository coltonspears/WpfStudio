using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.TableManager;
using WpfStudio.Extensibility.Ide.Problems;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Host.Tables;

/// <summary>
/// Keeps what a source has in the Problems pane.
/// </summary>
internal sealed class WatchedSource : IDisposable
{
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(50);

    private readonly string _name;
    private readonly IIdeProblems _problems;
    private readonly ITroubles _troubles;
    private readonly TableSink _sink;
    private readonly IDisposable? _subscription;
    private int _changes;

    /// <summary>
    /// Begins to watch a source.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <param name="problems">The pane.</param>
    /// <param name="troubles">Told when the source fails.</param>
    public WatchedSource(ITableDataSource source, IIdeProblems problems, ITroubles troubles)
    {
        _name = $"{source.Identifier}:{RuntimeHelpers.GetHashCode(source)}";
        _problems = problems;
        _troubles = troubles;
        _sink = new TableSink(() => _ = ShowAsync(Interlocked.Increment(ref _changes)));
        try
        {
            _subscription = source.Subscribe(_sink);
        }
        catch (Exception error)
        {
            troubles.Tell(source, error);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _subscription?.Dispose();
        _sink.RemoveAllEntries();
        _sink.RemoveAllSnapshots();
        _sink.RemoveAllFactories();
    }

    // Checkers change their entries many times in a row, so only what they have after a short pause is shown.
    private async Task ShowAsync(int change)
    {
        await Task.Delay(Pause).ConfigureAwait(false);
        if (change != Volatile.Read(ref _changes))
        {
            return;
        }

        try
        {
            var found = _sink.Read();
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            if (change == Volatile.Read(ref _changes))
            {
                _problems.Set(_name, found);
            }
        }
        catch (Exception error)
        {
            _troubles.Tell(_sink, error);
        }
    }
}
