using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Services;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// Keeps the entries of open files and tells listeners what happens to them.
/// </summary>
internal sealed class RunningDocuments : ObservableRecipient, IRunningDocuments, IFileOpener, IRecipient<DocumentChangedMessage>
{
    private const uint EditLock = (uint)_VSRDTFLAGS.RDT_EditLock;

    private readonly IIdeDocuments _documents;
    private readonly IOpenProjects _projects;
    private readonly Lazy<ITextViews> _views;
    private readonly Dictionary<IIdeDocument, RunningDocument> _open = [];
    private readonly Registrations<IVsRunningDocTableEvents> _listeners = new();
    private uint _lastCookie;

    /// <summary>
    /// Takes over the files that are open already.
    /// </summary>
    /// <param name="documents">The open documents.</param>
    /// <param name="projects">The projects they belong to.</param>
    /// <param name="views">The editors of the documents.</param>
    /// <param name="messenger">Tells what happens to documents.</param>
    public RunningDocuments(IIdeDocuments documents, IOpenProjects projects, Lazy<ITextViews> views, IMessenger messenger)
        : base(messenger)
    {
        _documents = documents;
        _projects = projects;
        _views = views;
        foreach (var document in documents.Open)
        {
            Of(document);
        }

        IsActive = true;
    }

    /// <inheritdoc/>
    public IReadOnlyList<RunningDocument> All => [.. _open.Values.OrderBy(document => document.Cookie)];

    /// <inheritdoc/>
    public RunningDocument? Active => _documents.Active is { } active ? Of(active) : null;

    /// <inheritdoc/>
    public RunningDocument? Find(uint cookie) => _open.Values.FirstOrDefault(document => document.Cookie == cookie);

    /// <inheritdoc/>
    public RunningDocument? Find(string path) => _documents.Find(path) is { } document ? Of(document) : null;

    /// <inheritdoc/>
    public RunningDocument Of(IIdeDocument document)
    {
        if (!_open.TryGetValue(document, out var running))
        {
            _lastCookie++;
            var data = new TextDocumentData(document, _documents);
            running = new RunningDocument(_lastCookie, document, data, new DocumentFrame(_lastCookie, new CodeWindow(data, _views), _documents, _projects));
            _open[document] = running;
        }

        return running;
    }

    /// <inheritdoc/>
    public RunningDocument? Open(string path)
    {
        var document = UiWait.For(() => NewDocumentStateScope.IsProvisional ? _documents.PreviewAsync(path) : _documents.OpenAsync(path));

        return document is null ? null : Of(document);
    }

    /// <inheritdoc/>
    public int Add(IVsRunningDocTableEvents? listener, out uint cookie) => _listeners.Add(listener, out cookie);

    /// <inheritdoc/>
    public int Remove(uint cookie) => _listeners.Remove(cookie);

    /// <inheritdoc/>
    public void Receive(DocumentChangedMessage message)
    {
        var document = Of(message.Document);
        foreach (var listener in _listeners.Items)
        {
            Tell(listener, document, message.Change);
        }

        // Others can't look the entry up by themselves: when the file closes, they might hear of it after the entry has gone.
        Messenger.Send(new RunningDocumentChangedMessage(document, message.Change));

        if (message.Change == DocumentChange.Closed)
        {
            _open.Remove(message.Document);
        }
    }

    IVsWindowFrame? IFileOpener.Open(string path) => Open(path)?.Frame;

    uint IFileOpener.CookieOf(string path) => Find(path)?.Cookie ?? 0;

    private static void Tell(IVsRunningDocTableEvents listener, RunningDocument document, DocumentChange change)
    {
        switch (change)
        {
            case DocumentChange.Opened:
                listener.OnAfterFirstDocumentLock(document.Cookie, EditLock, document.ReadLocks, document.EditLocks);
                listener.OnBeforeDocumentWindowShow(document.Cookie, fFirstShow: 1, document.Frame);
                break;
            case DocumentChange.Activated:
                listener.OnBeforeDocumentWindowShow(document.Cookie, fFirstShow: 0, document.Frame);
                break;
            case DocumentChange.Saving:
                (listener as IVsRunningDocTableEvents3)?.OnBeforeSave(document.Cookie);
                break;
            case DocumentChange.Saved:
                listener.OnAfterSave(document.Cookie);
                listener.OnAfterAttributeChange(document.Cookie, (uint)__VSRDTATTRIB.RDTA_DocDataIsNotDirty);
                break;
            case DocumentChange.Closed:
                listener.OnBeforeLastDocumentUnlock(document.Cookie, EditLock, dwReadLocksRemaining: 0, dwEditLocksRemaining: 0);
                listener.OnAfterDocumentWindowHide(document.Cookie, document.Frame);
                break;
        }
    }
}
