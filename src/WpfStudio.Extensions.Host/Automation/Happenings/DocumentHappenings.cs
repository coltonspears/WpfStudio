using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using EnvDTE;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Documents;

namespace WpfStudio.Extensions.Host.Automation.Happenings;

/// <summary>
/// Raises the events of documents.
/// </summary>
internal sealed class DocumentHappenings : ObservableRecipient, DocumentEvents, IRecipient<RunningDocumentChangedMessage>
{
    private readonly IAutomation _automation;
    private readonly Document? _only;
    private readonly List<DocumentHappenings> _filtered = [];

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="messenger">Tells of documents.</param>
    /// <param name="only">The one document that counts. Null for all.</param>
    public DocumentHappenings(IAutomation automation, IMessenger messenger, Document? only = null)
        : base(messenger)
    {
        _automation = automation;
        _only = only;
        IsActive = true;
    }

    /// <inheritdoc/>
    public event _dispDocumentEvents_DocumentSavedEventHandler? DocumentSaved;

    /// <inheritdoc/>
    public event _dispDocumentEvents_DocumentClosingEventHandler? DocumentClosing;

    /// <inheritdoc/>
    public event _dispDocumentEvents_DocumentOpeningEventHandler? DocumentOpening;

    /// <inheritdoc/>
    public event _dispDocumentEvents_DocumentOpenedEventHandler? DocumentOpened;

    /// <summary>
    /// The events of one document.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <returns>An object that raises only its events.</returns>
    public DocumentEvents Of(Document document)
    {
        var filtered = new DocumentHappenings(_automation, Messenger, document);

        // The messenger doesn't keep its recipients alive.
        _filtered.Add(filtered);

        return filtered;
    }

    /// <inheritdoc/>
    public void Receive(RunningDocumentChangedMessage message)
    {
        var document = _automation.Of(message.Document);
        if (_only is not null && !ReferenceEquals(_only, document))
        {
            return;
        }

        switch (message.Change)
        {
            case DocumentChange.Opened:
                DocumentOpening?.Invoke(document.FullName, document.ReadOnly);
                DocumentOpened?.Invoke(document);
                break;
            case DocumentChange.Saved:
                DocumentSaved?.Invoke(document);
                break;
            case DocumentChange.Closed:
                DocumentClosing?.Invoke(document);
                break;
        }
    }
}
