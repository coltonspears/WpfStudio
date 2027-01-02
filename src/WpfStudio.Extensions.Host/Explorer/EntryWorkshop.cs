using System.Runtime.CompilerServices;
using System.Windows.Threading;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// Makes the entries for the objects of extensions, always the same one for the same object, so that the tree keeps what is open.
/// </summary>
/// <param name="providers">The parts that have entries.</param>
/// <param name="troubles">Is told what goes wrong in them.</param>
internal sealed class EntryWorkshop(ITreeProviders providers, ITroubles troubles) : IEntryWorkshop
{
    private readonly ConditionalWeakTable<object, TranslatedEntry> _entries = [];
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    /// <inheritdoc/>
    public ITreeProviders Providers => providers;

    /// <inheritdoc/>
    public TranslatedEntry EntryOf(object item) => _entries.GetValue(item, made => new TranslatedEntry(made, this));

    /// <inheritdoc/>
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
            troubles.Tell(source, error);

            return otherwise;
        }
    }

    /// <summary>
    /// Has every entry ask the extensions again what is below it.
    /// </summary>
    public void Renew()
    {
        foreach (var (_, entry) in _entries)
        {
            entry.Renew();
        }
    }

    /// <inheritdoc/>
    public void Later(Action action) => _ = _dispatcher.BeginInvoke(DispatcherPriority.DataBind, action);
}
