using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Services;
using WpfStudio.Core.Documents;
using WpfStudio.Core.EditorConfig;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// <c>.editorconfig</c> files: each open document is given the properties that apply to it when it opens, and again when
/// an <c>.editorconfig</c> is saved or the editor settings change; "Add .editorconfig" writes a first one for the solution.
/// </summary>
public sealed partial class ShellViewModel
{
    private readonly EditorConfigResolver _editorConfig = new();
    // The shell itself already receives DocumentSavedMessage; a messenger takes one registration per recipient and message.
    private readonly object _editorConfigRecipient = new();

    /// <summary>Called once from the constructor, with the settings.</summary>
    private void InitializeFormatting()
    {
        Documents.CollectionChanged += DocumentsChangedForEditorConfig;
        Editor.PropertyChanged += EditorPreferenceChangedForFormatting;
        Editor.Formatting.PropertyChanged += FormattingPreferenceChanged;
        Messenger.Register<object, DocumentSavedMessage>(_editorConfigRecipient, (_, message) =>
        {
            if (message.Document.Name.Equals(EditorConfigResolver.FileName, StringComparison.OrdinalIgnoreCase)) RefreshEditorConfig();
        });
    }

    private void DisposeFormatting()
    {
        Documents.CollectionChanged -= DocumentsChangedForEditorConfig;
        Editor.PropertyChanged -= EditorPreferenceChangedForFormatting;
        Editor.Formatting.PropertyChanged -= FormattingPreferenceChanged;
        Messenger.UnregisterAll(_editorConfigRecipient);
        CancelCleanup();
    }

    private void DocumentsChangedForEditorConfig(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (args.NewItems is null) return;
        foreach (var editor in args.NewItems.OfType<EditorViewModel>())
        {
            editor.EditorConfig = _editorConfig.Resolve(editor.State.Path);
            editor.CleanupRequested += () => _ = GuardAsync(() => CleanupDocumentAsync(editor));
            AttachBodyRefactorings(editor);
        }
    }

    private void EditorPreferenceChangedForFormatting(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(EditorPreferences.TabSize) or nameof(EditorPreferences.InsertSpaces))
            foreach (var editor in Documents) editor.RefreshIndentation();
    }

    private void FormattingPreferenceChanged(object? sender, PropertyChangedEventArgs args) => ScheduleSettingsSave();

    /// <summary>Reads the <c>.editorconfig</c> files again for every open document.</summary>
    private void RefreshEditorConfig()
    {
        _editorConfig.Invalidate();
        foreach (var editor in Documents) editor.EditorConfig = _editorConfig.Resolve(editor.State.Path);
    }

    /// <summary>The <c>.editorconfig</c> properties of a file, open or not.</summary>
    internal EditorConfigProperties EditorConfigFor(string path) => _editorConfig.Resolve(path);

    /// <summary>Opens an <c>.editorconfig</c> named by the status bar's indentation menu.</summary>
    [RelayCommand]
    private Task OpenEditorConfigAsync(string? path) => GuardAsync(async () =>
    {
        if (path is not null && File.Exists(path)) await OpenDocumentAsync(path);
    });

    /// <summary>
    /// Writes a first <c>.editorconfig</c> at the solution's folder from the editor settings and the way most of its files
    /// are already laid out, through the change review. An existing file is never replaced.
    /// </summary>
    [RelayCommand]
    private Task AddEditorConfigAsync() => GuardAsync(async () =>
    {
        if (Workspace is null || Path.GetDirectoryName(Workspace.Path) is not { } root)
        {
            Status = "Open a solution or project first: the .editorconfig goes in its folder.";
            return;
        }
        var path = Path.Combine(root, EditorConfigResolver.FileName);
        if (File.Exists(path) || _store.Find(path) is not null)
        {
            Status = "This solution already has an .editorconfig. It was opened so you can edit it.";
            await OpenDocumentAsync(path);
            return;
        }
        Status = "Reading how the solution's files are laid out…";
        int size = Editor.TabSize;
        bool spaces = Editor.InsertSpaces, trim = Editor.TrimTrailingWhitespace, final = Editor.EnsureFinalNewline;
        var text = await Task.Run(() => EditorConfigTemplate.Create(EditorConfigTemplate.Sample(root, _lifetime.Token), size, spaces, trim, final), _lifetime.Token);
        if (File.Exists(path) || _store.Find(path) is not null)
        {
            Status = "An .editorconfig appeared in the solution folder meanwhile; it was left as it is.";
            return;
        }
        var change = new FileChange(path, "", text, "New file");
        if (!await PreviewAsync("Add .editorconfig", [change], "Indentation and line endings follow what most of the solution's files already do; the editor settings fill in the rest."))
        {
            Status = "No .editorconfig was added.";
            return;
        }
        await ApplyChangesAsync([change]);
        if (Documents.FirstOrDefault(document => document.State.Path.Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) is { } editor && await SaveDocumentAsync(editor))
        {
            RefreshEditorConfig();
            Status = "Added .editorconfig. Open files now follow it.";
        }
    });
}
