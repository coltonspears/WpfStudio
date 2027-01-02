using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Editing.Adapters;
using WpfStudio.Extensions.Host.Editing.Parts;
using WpfStudio.Extensions.Host.NewModel.Editors;

namespace WpfStudio.Extensions.Host.Editing.Sessions;

/// <summary>
/// Lets extensions into the editors of the window. As long as no extension has anything for editors, and none asks for one, this only
/// keeps a list of them.
/// </summary>
internal sealed class EditorExtensions : ObservableRecipient, IEditorExtensions, IOpenSessions, ITextViews, IFileKinds, IRecipient<EditorPartsAddedMessage>, IRecipient<DocumentChangedMessage>
{
    private readonly ExtensionComposition _composition;
    private readonly IIdeDocuments _documents;
    private readonly DocumentKinds _kinds;
    private readonly List<OpenEditor> _editors = [];
    private SessionParts? _parts;
    private bool _isOpen;

    /// <summary>
    /// Waits for extensions.
    /// </summary>
    /// <param name="composition">The parts of extensions.</param>
    /// <param name="documents">The documents of the window.</param>
    /// <param name="kinds">The kinds of files that extensions of the newer model add.</param>
    /// <param name="messenger">Tells of extensions and documents.</param>
    public EditorExtensions(ExtensionComposition composition, IIdeDocuments documents, DocumentKinds kinds, IMessenger messenger)
        : base(messenger)
    {
        _composition = composition;
        _documents = documents;
        _kinds = kinds;
        IsActive = true;
    }

    /// <inheritdoc/>
    public IVsTextView? Active => _documents.Active is { } active ? Of(active.Path).FirstOrDefault(IsFocused) ?? Of(active.Path).FirstOrDefault() : null;

    /// <inheritdoc/>
    public IDisposable Attach(EditorSite site)
    {
        var editor = new OpenEditor(site, closed => _editors.Remove(closed));
        _editors.Add(editor);
        if (_isOpen)
        {
            Open(editor);
        }

        return editor;
    }

    /// <inheritdoc/>
    public IReadOnlyList<IVsTextView> Of(string path) =>
    [
        .. _editors
            .Where(editor => editor.Site.Document.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
            .ToList()
            .Select(Open)
            .Select(session => session?.Older)
            .OfType<IVsTextView>()
    ];

    /// <inheritdoc/>
    public ViewSession? Find(string path)
    {
        ViewSession? first = null;
        foreach (var editor in _editors)
        {
            if (editor.Session is not { } session || !editor.Site.Document.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (session.View.HasAggregateFocus)
            {
                return session;
            }

            first ??= session;
        }

        return first;
    }

    /// <inheritdoc/>
    public string? KindOf(string path) => _parts?.Kinds.NewNameOf(path) ?? _kinds.KindOf(path);

    /// <inheritdoc/>
    public void Receive(EditorPartsAddedMessage message) => _ = OpenAllAsync();

    /// <inheritdoc/>
    public void Receive(DocumentChangedMessage message)
    {
        if (_parts?.Texts.Find(message.Document.Path) is not { } text)
        {
            return;
        }

        switch (message.Change)
        {
            case DocumentChange.Saved:
                text.TextFile?.OnSaved();
                break;
            case DocumentChange.Configured:
                foreach (var editor in EditorsOf(message.Document))
                {
                    editor.Session?.Settings.ReadConventions();
                }

                break;
            case DocumentChange.Closed:
                foreach (var editor in EditorsOf(message.Document))
                {
                    editor.Dispose();
                }

                _parts.Texts.Close(text);
                break;
        }
    }

    private List<OpenEditor> EditorsOf(IIdeDocument document) => [.. _editors.Where(editor => ReferenceEquals(editor.Site.Document, document))];

    private static bool IsFocused(IVsTextView view) => view is TextViewAdapter { View.HasAggregateFocus: true };

    // Reading the libraries of extensions takes a moment, which must not be one in which the user can't type.
    private async Task OpenAllAsync()
    {
        try
        {
            await Task.Run(_composition.Prepare);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Tell(error);

            return;
        }

        _isOpen = true;
        foreach (var editor in _editors.ToList())
        {
            Open(editor);
        }
    }

    private ViewSession? Open(OpenEditor editor)
    {
        if (editor.Session is null)
        {
            try
            {
                editor.Session = Open(editor.Site, TakeParts());
                Messenger.Send(new ViewOpenedMessage(editor.Session.View));
                if (_parts?.Languages.Lenses.Providers.Any() == true)
                {
                    Messenger.Send(new LensesChangedMessage(editor.Site.Document.Path));
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // The file must open whatever is wrong with the extensions.
                Tell(error);
            }
        }

        return editor.Session;
    }

    private static ViewSession Open(EditorSite site, SessionParts parts)
    {
        var subject = new ViewSubject(parts.Texts.Get(site.Document, site.Editor.Document))
        {
            Older = new OlderForm(new TextViewAdapter(), parts.Documents.Of(site.Document).Data)
        };

        return new ViewSession(site, subject, parts);
    }

    private SessionParts TakeParts()
    {
        if (_parts is null)
        {
            _parts = ((IComponentModel)_composition).GetService<SessionParts>();
            _parts.Languages.Clients.Begin();
            Messenger.Send(new FileTypesChangedMessage());
        }

        return _parts;
    }

    private void Tell(Exception error) => Messenger.Send(new ExtensionTroubleMessage(Loading.Owners.Of(error) ?? "Editor extensions", error));
}
