using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Explorer;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// Makes the rows for entries, always the same one for the same entry, so that a tree that is built anew keeps what was open.
/// </summary>
/// <param name="messenger">Is told when an extension fails.</param>
public sealed class RowWorkshop(IMessenger messenger)
{
    private readonly ConditionalWeakTable<ExplorerEntry, EntryRow> _rows = [];

    /// <summary>
    /// The entries that have a row.
    /// </summary>
    public IReadOnlyList<ExplorerEntry> Entries => [.. _rows.Select(row => row.Key)];

    /// <summary>
    /// The row for an entry.
    /// </summary>
    /// <param name="entry">The entry.</param>
    public EntryRow RowOf(ExplorerEntry entry) => _rows.GetValue(entry, made => new EntryRow(made, this));

    /// <summary>
    /// Asks an extension for something, and tells the user when it fails.
    /// </summary>
    /// <typeparam name="T">What is asked for.</typeparam>
    /// <param name="source">The extension's object.</param>
    /// <param name="ask">Asks for it.</param>
    /// <param name="otherwise">What to go on with when it fails.</param>
    public T Try<T>(object source, Func<T> ask, T otherwise)
    {
        try
        {
            return ask();
        }
        catch (OperationCanceledException)
        {
            return otherwise;
        }
        catch (Exception error)
        {
            Tell(source, error);

            return otherwise;
        }
    }

    /// <summary>
    /// Tells the user that an extension failed.
    /// </summary>
    /// <param name="source">The extension's object.</param>
    /// <param name="error">What went wrong.</param>
    public void Tell(object source, Exception error) => messenger.Send(new ExtensionTroubleMessage(source.GetType().Assembly.GetName().Name ?? "", error));
}
