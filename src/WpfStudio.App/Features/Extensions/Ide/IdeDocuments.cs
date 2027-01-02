using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;
using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// The open editors, for extensions.
/// </summary>
public sealed class IdeDocuments : ObservableRecipient, IIdeDocuments, IRecipient<DocumentSavedMessage>, IRecipient<DocumentSavingMessage>, IRecipient<EditorConfigRefreshedMessage>
{
    private readonly ShellViewModel _shell;
    private readonly ConditionalWeakTable<EditorViewModel, IdeDocument> _documents = [];

    /// <summary>
    /// Begins to follow the editors.
    /// </summary>
    /// <param name="shell">The window.</param>
    /// <param name="messenger">Passes on what happens to documents.</param>
    public IdeDocuments(ShellViewModel shell, IMessenger messenger)
        : base(messenger)
    {
        _shell = shell;
        _shell.Documents.CollectionChanged += OnDocumentsChanged;
        _shell.PropertyChanged += OnShellChanged;
        foreach (var editor in _shell.Documents)
        {
            editor.State.ContentChanged += OnTextChanged;
        }

        IsActive = true;
    }

    /// <inheritdoc/>
    public IReadOnlyList<IIdeDocument> Open => [.. _shell.Documents.Select(Of)];

    /// <inheritdoc/>
    public IIdeDocument? Active => _shell.ActiveDocument is { } editor ? Of(editor) : null;

    /// <inheritdoc/>
    public IIdeDocument? Find(string path) => _shell.Documents.FirstOrDefault(editor => editor.State.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } open ? Of(open) : null;

    /// <inheritdoc/>
    public Task<IIdeDocument?> OpenAsync(string path) => ShowAsync(path, _shell.OpenDocumentAsync);

    /// <inheritdoc/>
    public Task<IIdeDocument?> PreviewAsync(string path) => ShowAsync(path, _shell.DocumentSessions.PreviewDocumentAsync);

    /// <inheritdoc/>
    public Task<bool> SaveAsync(IIdeDocument document) => document is IdeDocument { Editor: var editor } ? _shell.DocumentSessions.SaveDocumentAsync(editor) : Task.FromResult(false);

    /// <inheritdoc/>
    public async Task<bool> CloseAsync(IIdeDocument document, UnsavedText unsaved)
    {
        if (document is not IdeDocument { Editor: var editor } || (unsaved == UnsavedText.Save && document.IsDirty && !await SaveAsync(document)))
        {
            return false;
        }

        return await _shell.CloseDocumentAsync(editor, discardChanges: unsaved == UnsavedText.Drop);
    }

    /// <inheritdoc/>
    public Task CompareAsync(string left, string right, string title) => _shell.CompareAsync(left, right);

    /// <inheritdoc/>
    public void Receive(DocumentSavingMessage message) => Send(message.Document, DocumentChange.Saving);

    /// <inheritdoc/>
    public void Receive(DocumentSavedMessage message) => Send(message.Document, DocumentChange.Saved);

    /// <inheritdoc/>
    public void Receive(EditorConfigRefreshedMessage message)
    {
        foreach (var document in Open)
        {
            Messenger.Send(new DocumentChangedMessage(document, DocumentChange.Configured));
        }
    }

    private async Task<IIdeDocument?> ShowAsync(string path, Func<string, Task> showAsync)
    {
        if (!System.IO.File.Exists(path))
        {
            return null;
        }

        await showAsync(path);

        return Find(System.IO.Path.GetFullPath(path));
    }

    private IdeDocument Of(EditorViewModel editor) => _documents.GetValue(editor, static editor => new IdeDocument(editor));

    private void Send(DocumentState state, DocumentChange change)
    {
        if (_shell.Documents.FirstOrDefault(editor => ReferenceEquals(editor.State, state)) is { } saved)
        {
            Messenger.Send(new DocumentChangedMessage(Of(saved), change));
        }
    }

    private void OnDocumentsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // A tab that only moves is taken out and put in again.
        foreach (var editor in e.Action == NotifyCollectionChangedAction.Move ? [] : e.OldItems?.OfType<EditorViewModel>() ?? [])
        {
            editor.State.ContentChanged -= OnTextChanged;
            Messenger.Send(new DocumentChangedMessage(Of(editor), DocumentChange.Closed));
        }

        foreach (var editor in e.Action == NotifyCollectionChangedAction.Move ? [] : e.NewItems?.OfType<EditorViewModel>() ?? [])
        {
            editor.State.ContentChanged += OnTextChanged;
            Messenger.Send(new DocumentChangedMessage(Of(editor), DocumentChange.Opened));
        }
    }

    private void OnTextChanged(object? sender, EventArgs e)
    {
        if (sender is DocumentState state)
        {
            Send(state, DocumentChange.Edited);
        }
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.ActiveDocument) && Active is { } active)
        {
            Messenger.Send(new DocumentChangedMessage(active, DocumentChange.Activated));
        }
    }
}
