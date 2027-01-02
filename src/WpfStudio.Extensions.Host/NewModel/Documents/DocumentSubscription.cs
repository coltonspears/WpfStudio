using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.RpcContracts.Documents;
using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensions.Host.NewModel.Documents;

/// <summary>
/// Tells an extension what happens to open files.
/// </summary>
internal sealed class DocumentSubscription : ObservableRecipient, IRecipient<DocumentChangedMessage>, IDisposable
{
    private readonly IDocumentEventsListener _listener;
    private readonly Regex? _filter;
    private readonly SerialWork _work;
    private readonly Action<DocumentSubscription> _end;
    private Uri? _shown;

    /// <summary>
    /// Begins to tell.
    /// </summary>
    /// <param name="listener">The extension's object.</param>
    /// <param name="filter">The files it is for. Null for all.</param>
    /// <param name="work">Calls the extension.</param>
    /// <param name="messenger">Tells what happens.</param>
    /// <param name="end">Hears when the extension has heard enough.</param>
    public DocumentSubscription(IDocumentEventsListener listener, Regex? filter, SerialWork work, IMessenger messenger, Action<DocumentSubscription> end)
        : base(messenger)
    {
        _listener = listener;
        _filter = filter;
        _work = work;
        _end = end;
        IsActive = true;
    }

    /// <inheritdoc/>
    public void Receive(DocumentChangedMessage message)
    {
        var file = new Uri(message.Document.Path);
        switch (message.Change)
        {
            case DocumentChange.Opened:
                Tell(file, _listener.OpenedAsync);
                break;
            case DocumentChange.Saving:
                Tell(file, _listener.SavingAsync);
                break;
            case DocumentChange.Saved:
                Tell(file, _listener.SavedAsync);
                break;
            case DocumentChange.Activated:
                Show(file);
                break;
            case DocumentChange.Closed:
                _shown = _shown == file ? null : _shown;
                Tell(file, _listener.ClosedAsync);
                break;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        IsActive = false;
        _end(this);
    }

    private void Show(Uri file)
    {
        if (_shown == file)
        {
            return;
        }

        if (_shown is { } before)
        {
            Tell(before, _listener.HiddenAsync);
        }

        _shown = file;
        Tell(file, _listener.ShownAsync);
    }

    private void Tell(Uri file, Func<DocumentEventArgs, CancellationToken, Task> call)
    {
        if (_filter?.IsMatch(file.LocalPath) ?? true)
        {
            _ = _work.AddAsync(() => call(new DocumentEventArgs(file), CancellationToken.None));
        }
    }
}
