using System.Collections.Specialized;
using WpfStudio.App.Features.Resources;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.ViewModels;

/// <summary>The shell as the host of .resx editing: the table of each .resx tab, the generated class and Move to resource.</summary>
public sealed partial class ShellViewModel : IResxEditingHost
{
    /// <summary>The .resx tables, the generated classes and the Move to resource form.</summary>
    public ResxEditingCoordinator ResxEditing { get; private set; } = null!;

    private void InitializeResources()
    {
        ResxEditing = new(this, Messenger, _paths.DataDirectory);
        Documents.CollectionChanged += ResourceDocumentsChanged;
    }

    private void ResourceDocumentsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (args.Action == NotifyCollectionChangedAction.Reset) return;
        foreach (EditorViewModel editor in args.OldItems ?? Array.Empty<EditorViewModel>()) ResxEditing.Detach(editor);
        foreach (EditorViewModel editor in args.NewItems ?? Array.Empty<EditorViewModel>()) ResxEditing.Attach(editor);
    }

    /// <summary>Moves the string literal or XAML attribute text under the caret into a .resx.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private Task MoveToResourceAsync() => ActiveDocument is { } editor ? ResxEditing.MoveToResourceAsync(editor) : Task.CompletedTask;

    IUiDispatcher IResxEditingHost.UiDispatcher => _dispatcher;
    DocumentStore IResxEditingHost.DocumentStore => _store;
    IReadOnlyList<WorkspaceProject> IResxEditingHost.LoadedProjects => Projects.ToArray();
    EditorViewModel? IResxEditingHost.ActiveEditor => ActiveDocument;
    void IResxEditingHost.Reveal(string path) => _desktop.Reveal(path);
    void IResxEditingHost.AppendOutput(string line) => AppendOutput(line);
    void IResxEditingHost.ReportFault(Exception fault) => ReportBackgroundFault(fault);

    void IResxEditingHost.OverlayChanged()
    {
        UpdateDesignerOverlay();
        if (ResxEditing.MoveToResource.IsOpen) Designer.IsOverlayOpen = true;
    }

    void IResxEditingHost.ShowDocumentInBackground(DocumentState document)
    {
        if (Documents.Any(open => ReferenceEquals(open.State, document))) return;
        var active = ActiveDocument;
        AddDocument(document);
        if (active is not null && Documents.Contains(active)) ActiveDocument = active;
    }

    async Task<bool> IResxEditingHost.SaveDocumentAsync(DocumentState document)
    {
        if (Documents.FirstOrDefault(open => ReferenceEquals(open.State, document)) is { } editor) return await SaveDocumentAsync(editor);
        await _store.SaveAsync(document);
        return !document.IsDirty;
    }

    async Task<bool> IResxEditingHost.ReviewAndApplyAsync(string title, IReadOnlyList<FileChange> changes, string warnings)
    {
        if (!await PreviewAsync(title, changes, warnings)) return false;
        await ApplyChangesAsync(changes);
        return true;
    }

    async Task<bool> IResxEditingHost.RenameCSharpSymbolAsync(DocumentState document, int offset, string newName)
    {
        if (!_workspace.IsConnected)
        {
            Status = "The language worker is not running, so C# uses were not renamed.";
            return false;
        }
        var editor = Documents.FirstOrDefault(open => ReferenceEquals(open.State, document));
        if (editor is null) return false;
        await SynchronizeSymbolBuffersAsync(editor);
        var current = CaptureSymbolContext(editor);
        var result = await _workspace.RenameAsync(new(document.Path, offset, document.Version, newName, document.Content, null, SymbolXamlOverlays()), _lifetime.Token);
        if (!current()) throw new InvalidOperationException("The generated class changed while it was being renamed. Rename again.");
        await PreviewSymbolRenameAsync(editor, result, current);
        return true;
    }
}
