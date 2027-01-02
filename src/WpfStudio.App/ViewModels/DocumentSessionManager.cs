using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using WpfStudio.App.Features.Debugging;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.WpfExplorer;
using WpfStudio.App.Features.XamlAnalysis;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Runtime.Debugging;
using WpfStudio.Workspace.Testing;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

internal interface IDocumentSessionHost
{
    ObservableCollection<EditorViewModel> Documents { get; }
    EditorViewModel? ActiveDocument { get; set; }
    string Status { get; set; }
    bool ShowInlayHints { get; }
    bool ShowInlineBlame { get; }
    bool ShowCodeLens { get; }
    bool ShowQuickInfo { get; }
    bool IsNavigatingBindingSource { get; }
    bool IsRevealingDesignerSelection { get; }
    CancellationToken Lifetime { get; }
    DocumentStore Store { get; }
    WorkspaceClient WorkspaceClient { get; }
    XamlCompletionService XamlCompletion { get; }
    XamlResourceContext XamlResources { get; }
    IUiDispatcher Dispatcher { get; }
    IUserDialogService Dialogs { get; }
    IMessenger Messenger { get; }
    ILogger Logger { get; }
    EditorPreferences Editor { get; }
    PerfLog Performance { get; }
    CodeAssistPreferences CodeAssist { get; }
    ReferenceCountMemory ReferenceCounts { get; }
    DebuggerViewModel Debugger { get; }
    DesignerViewModel Designer { get; }
    ImageDocumentsViewModel Images { get; }
    StudioFeatures Features { get; }
    AutoSaveCoordinator AutoSave { get; }
    ExternalChangesViewModel ExternalChanges { get; }
    BreakpointEditingViewModel Breakpoints { get; }
    ProjectXamlAnalysisCoordinator XamlAnalysis { get; }
    WpfExplorerViewModel WpfExplorer { get; }
    IAsyncRelayCommand FindReferencesCommand { get; }
    IAsyncRelayCommand OpenGitCommand { get; }
    Task GuardAsync(Func<Task> action);
    void AppendOutput(string line);
    void OpenUrl(string url);
    Task ApplyXamlCodeActionAsync(EditorViewModel editor, XamlCodeAction action);
    Task ApplyXamlRefactoringAsync(EditorViewModel editor, XamlRefactoringItem item);
    Task ApplyCSharpCodeActionAsync(EditorViewModel editor, CodeActionEntry action);
    void ConfigureXamlContext(EditorViewModel editor);
    Task HandleEditorActionAsync(EditorViewModel editor, EditorAction action);
    /// <summary>What the test a lens is above did when it last ran.</summary>
    TestOutcome OutcomeOfTest(CodeLensEntry entry);
    Task RunTestOfLensAsync(CodeLensEntry entry, bool debug);
    /// <summary>Whether the open projects hold the file, or may: which files they hold is only known once they have loaded.</summary>
    bool IsInWorkspace(string path);
    void RefreshEditorDiagnostics();
    void RefreshRelated(EditorViewModel editor);
    /// <summary>An editor joined the tabs: its navigation bar, pin and places are wired to the shell.</summary>
    void DocumentOpened(EditorViewModel editor);
    /// <summary>A tab is about to close by itself, not with its workspace; it can be reopened.</summary>
    void TabClosing(IDocumentTab tab);
    void NotifyWelcomeVisibleChanged();
    /// <summary>Brings the tab that was in front before to the front again, after the active one closed.</summary>
    void ActivateRecentTab();
    Task RefreshWpfAsync();
    /// <summary>Formats and tidies a document before an explicit save; returns a note for the status bar, or an empty string.</summary>
    Task<string> PrepareSaveAsync(EditorViewModel document);
    /// <summary>Shows a binary file in quick look instead of the editor; false when it cannot be shown.</summary>
    Task<bool> QuickLookAsync(string path);
}

/// <summary>
/// Manages open editor documents: opening, closing, saving, <see cref="IDocumentSessionHost.ActiveDocument"/>
/// transitions, <see cref="DocumentState.ContentChanged"/> subscription lifetime, and crash-recovery persistence.
/// </summary>
internal sealed class DocumentSessionManager(IDocumentSessionHost host)
{
    private Task? _recoveryLoop;
    private int _previewRequest;
    // Files on their way to a tab. One can be in it twice: a double-click asks for the preview, and then for the file.
    private readonly List<string> _reading = [];

    /// <summary>
    /// Shows a file in the preview tab: a new tab, for which the preview tab there was closes. A file that has a tab comes to the front
    /// as it is, and one the editor does not show stays closed.
    /// </summary>
    public async Task PreviewDocumentAsync(string path)
    {
        path = Path.GetFullPath(path);
        var opening = FileTypes.For(path).Opening;
        if (opening == FileOpening.Binary) return;
        // Of several files clicked in a row, only the last one is still wanted once it has been read.
        int request = ++_previewRequest;
        if (TabOf(path) is { } open)
        {
            if (open is ImageDocumentViewModel shown) host.Images.Active = shown;
            else host.ActiveDocument = (EditorViewModel)open;
            return;
        }
        var replaced = Tabs().Where(tab => tab.IsPreview).ToArray();
        if (opening == FileOpening.Image)
        {
            var loading = host.Images.OpenAsync(path);
            if (host.Images.Find(path) is { } image) image.IsPreview = !image.IsPinned;
            await loading;
        }
        else
        {
            bool isRead = host.Store.Find(path) is not null;
            _reading.Add(path);
            try
            {
                var document = await host.Store.OpenAsync(path);
                if (TabOf(path) is not null) return;
                if (request != _previewRequest)
                {
                    // Whoever else waits for the file gets this document.
                    if (!isRead && _reading.Count(other => other.Equals(path, StringComparison.OrdinalIgnoreCase)) == 1) host.Store.Close(document);
                    return;
                }
                AddDocument(document);
            }
            finally
            {
                _reading.Remove(path);
            }
            if (TabOf(path) is EditorViewModel { IsPinned: false } added) PreviewUntilEdited(added);
        }
        foreach (var tab in replaced.Where(tab => tab.IsPreview))
        {
            if (tab is ImageDocumentViewModel image) CloseImage(image);
            else if (tab is EditorViewModel { State.IsDirty: false } editor && host.Documents.Contains(editor)) await CloseDocumentAsync(editor);
        }
    }

    private IEnumerable<IDocumentTab> Tabs() => host.Documents.Concat<IDocumentTab>(host.Images.Items);

    private IDocumentTab? TabOf(string path) => Tabs().FirstOrDefault(tab => tab.ContentId.Equals(path, StringComparison.OrdinalIgnoreCase));

    private static void PreviewUntilEdited(EditorViewModel editor)
    {
        editor.IsPreview = true;
        editor.State.ContentChanged += OnChanged;

        void OnChanged(object? sender, EventArgs args)
        {
            // Another program changing the file is no reason to keep its tab.
            if (!editor.State.IsDirty) return;
            editor.State.ContentChanged -= OnChanged;
            editor.IsPreview = false;
        }
    }

    public async Task OpenDocumentAsync(string path)
    {
        await OpenTabAsync(path);
        // Opened on purpose, so it is no longer only a look at the file.
        if (TabOf(Path.GetFullPath(path)) is { } tab) tab.IsPreview = false;
    }

    private async Task OpenTabAsync(string path)
    {
        switch (FileTypes.For(path).Opening)
        {
            case FileOpening.Image: await host.Images.OpenAsync(path); return;
            // Quick look shows what the editor does not open. A file that is gone has nothing to show, and the status says where such files are managed.
            case FileOpening.Binary:
                if (!await host.QuickLookAsync(path)) host.Status = "Manage binary assets through WPF Explorer; this file is not editable source text";
                return;
        }
        path = Path.GetFullPath(path);
        _reading.Add(path);
        try
        {
            AddDocument(host.Store.Find(path) ?? await host.Store.OpenAsync(path));
        }
        finally
        {
            _reading.Remove(path);
        }
    }

    public void AddDocument(DocumentState state)
    {
        var existing = host.Documents.FirstOrDefault(d => d.State.Path.Equals(state.Path, StringComparison.OrdinalIgnoreCase));
        if (existing != null) { host.ActiveDocument = existing; return; }
        var vm = new EditorViewModel(state, host.WorkspaceClient, host.XamlCompletion, host.Dispatcher, host.AppendOutput, host.XamlResources)
        {
            Preferences = host.Editor,
            Preview = DocumentPreviewViewModel.For(state, host.Editor, host.Dispatcher, message => { host.Status = message; host.AppendOutput(message); }),
            Performance = host.Performance.Monitor,
            CodeAssist = host.CodeAssist.Engine,
            ShownEditors = host.Features.Extensions.Added.Editors,
            CodeHelp = host.Features.Extensions.Added.CodeHelp,
            ReferenceCounts = host.ReferenceCounts,
            DataTipEvaluator = (expression, token) => host.Debugger.IsStopped ? host.Debugger.EvaluateDataTipAsync(expression, token) : Task.FromResult<string?>(null),
            DataTipValueEvaluator = (expression, token) => host.Debugger.IsStopped ? host.Debugger.EvaluateDataTipValueAsync(expression, token) : Task.FromResult<DebugVariableViewModel?>(null),
            DataTipWatch = expression => host.GuardAsync(async () => { await host.Debugger.AddWatchAsync(expression); host.Debugger.SelectedTab = 1; }),
            DataTipPin = (expression, line) => host.Breakpoints.TogglePinAsync(state.Path, line, expression),
            IsValuePinned = (expression, line) => host.Debugger.IsPinned(state.Path, line, expression),
            XamlCodeActionApplier = host.ApplyXamlCodeActionAsync,
            XamlRefactoringApplier = (editor, item) => host.GuardAsync(() => host.ApplyXamlRefactoringAsync(editor, item)),
            CSharpCodeActionApplier = (editor, action) => host.GuardAsync(() => host.ApplyCSharpCodeActionAsync(editor, action)),
            ShowInlayHints = host.ShowInlayHints,
            ShowInlineBlame = host.ShowInlineBlame,
            ShowCodeLens = host.ShowCodeLens,
            ShowQuickInfo = host.ShowQuickInfo,
            IsInWorkspace = () => host.IsInWorkspace(state.Path)
        };
        state.ContentChanged += OnDocumentContentChanged;
        vm.CodeLensRequested += (entry, position) => _ = host.GuardAsync(async () =>
        {
            host.ActiveDocument = vm;
            vm.Navigate(Math.Min(position, vm.State.Content.Length));
            await host.FindReferencesCommand.ExecuteAsync(null);
        });
        vm.TestOutcomes = host.OutcomeOfTest;
        vm.TestRequested += (entry, debug) => _ = host.GuardAsync(() => host.RunTestOfLensAsync(entry, debug));
        vm.RefreshGitAsync(host.Features.GitService, host.Lifetime).Forget(vm.ReportFault);
        vm.BlameCommitRequested += line => _ = host.GuardAsync(async () => { await host.OpenGitCommand.ExecuteAsync(null); host.Features.Git.ShowCommit(line, vm.GitBase?.RelativePath); });
        host.ConfigureXamlContext(vm);
        vm.RecallCodeLenses();
        vm.BreakpointRequested += line => _ = host.GuardAsync(() => host.Debugger.ToggleBreakpointAsync(state.Path, line));
        vm.ActionRequested += action => _ = host.GuardAsync(() => host.HandleEditorActionAsync(vm, action));
        vm.ContextChanged += () =>
        {
            if (ReferenceEquals(vm, host.ActiveDocument))
            {
                if (!host.IsNavigatingBindingSource && !host.IsRevealingDesignerSelection) host.Designer.SelectSource(vm.State.Path, vm.State.CaretOffset);
            }
        };
        vm.Diagnostics.CollectionChanged += (_, _) => host.RefreshEditorDiagnostics();
        vm.OpenRequested += path => _ = host.GuardAsync(() => OpenDocumentAsync(path));
        if (vm.Preview is { } preview)
        {
            preview.FileRequested += path => _ = host.GuardAsync(() => OpenDocumentAsync(path));
            preview.AddressRequested += address => _ = host.GuardAsync(() => { host.OpenUrl(address); return Task.CompletedTask; });
        }
        host.RefreshRelated(vm);
        host.Documents.Add(vm); host.ActiveDocument = vm; host.Breakpoints.RefreshMarkers();
        host.DocumentOpened(vm);
        host.XamlAnalysis.TrackDocument(state);
        host.NotifyWelcomeVisibleChanged();
    }

    private void OnDocumentContentChanged(object? sender, EventArgs args) => host.AutoSave.Schedule();

    public async Task<bool> CloseDocumentAsync(EditorViewModel document, bool discardChanges = false)
    {
        using var holdAutoSave = await host.AutoSave.SuspendAsync();
        if (discardChanges) await host.Store.DeleteRecoveryAsync(document.State.Path);
        else if (document.State.IsDirty)
        {
            var decision = await host.Dialogs.AskSaveAsync(document.State.Name);
            if (decision == SaveDecision.Cancel) return false;
            if (decision == SaveDecision.Save && !await SaveDocumentAsync(document)) return false;
            if (decision == SaveDecision.Discard) await host.Store.DeleteRecoveryAsync(document.State.Path);
        }
        if (host.Designer.SourcePath == document.State.Path) await host.Designer.CloseAsync();
        document.State.ContentChanged -= OnDocumentContentChanged;
        host.TabClosing(document);
        document.Dispose(); host.Documents.Remove(document); host.Store.Close(document.State);
        // Update ActiveDocument immediately before awaiting worker close / WPF refresh so no disposed document remains active.
        if (ReferenceEquals(host.ActiveDocument, document))
        {
            host.ActiveDocument = host.Documents.LastOrDefault();
            if (host.ActiveDocument is null) host.ActivateRecentTab();
        }
        host.NotifyWelcomeVisibleChanged();
        // Reconcile saved/discarded text before exposing closed-file index issues again. The watcher may not have reported the save yet.
        bool indexIsBehind = document.State.Extension == ".xaml" && host.WpfExplorer.Index?.Texts.TryGetValue(document.State.Path, out var indexedText) == true && indexedText != document.State.Content;
        if (indexIsBehind) host.XamlAnalysis.MarkIndexStale(document.State.Path);
        host.XamlAnalysis.UntrackDocument(document.State);
        // Queue the worker close before awaiting index refresh. A reopened
        // editor must synchronize after this old buffer has been retired.
        if (document.IsCSharp || document.IsXaml)
            try
            {
                // The project's scan answers for a page once no editor does. A change announces itself, and is scanned for anyway.
                if (!await host.WorkspaceClient.CloseDocumentAsync(document.State.Path) && document.IsXaml) host.XamlAnalysis.RequestKeepingResults();
            }
            catch (Exception ex) { host.AppendOutput("Language document close: " + ex.Message); }
        if (indexIsBehind) await host.RefreshWpfAsync();
        else host.RefreshEditorDiagnostics();
        return true;
    }

    /// <summary>
    /// Closes every tab before the workspace changes, asking about each unsaved document first. Nothing is closed when any
    /// answer is Cancel or a save fails.
    /// </summary>
    public async Task<bool> CloseAllDocumentsForWorkspaceAsync()
    {
        if (host.Documents.Count == 0) { CloseImages(); return true; }
        // Until every tab is closed, automatic saving must not write edits that are about to be discarded.
        using var holdAutoSave = await host.AutoSave.SuspendAsync();
        var closing = host.Documents.ToArray();
        var discard = new List<EditorViewModel>();
        foreach (var doc in closing.Where(d => d.State.IsDirty))
        {
            var decision = await host.Dialogs.AskSaveAsync(doc.State.Name);
            if (decision == SaveDecision.Cancel) return false;
            if (decision == SaveDecision.Save && !await SaveDocumentAsync(doc)) return false;
            if (decision == SaveDecision.Discard) discard.Add(doc);
        }
        // Do not discard anything until all close decisions have succeeded.
        foreach (var doc in closing)
        {
            if (discard.Contains(doc)) await host.Store.DeleteRecoveryAsync(doc.State.Path);
            if (host.Designer.SourcePath == doc.State.Path) await host.Designer.CloseAsync();
            doc.State.ContentChanged -= OnDocumentContentChanged;
            doc.Dispose(); host.Documents.Remove(doc); host.Store.Close(doc.State); host.XamlAnalysis.UntrackDocument(doc.State);
        }
        CloseImages();
        host.ActiveDocument = null; host.NotifyWelcomeVisibleChanged();
        return true;
    }

    public void CloseImage(ImageDocumentViewModel image) { host.TabClosing(image); host.Images.Close(image); }
    private void CloseImages() { foreach (var image in host.Images.Items.ToArray()) host.Images.Close(image); }

    /// <summary>Closes tabs one at a time; Cancel on a save prompt keeps that tab and the ones after it open.</summary>
    public async Task CloseTabsAsync(IReadOnlyList<IDocumentTab> tabs)
    {
        var closed = 0;
        // The caller's list can be the open tabs themselves, which change with every tab that closes.
        tabs = [.. tabs];
        // Images are never unsaved, so nothing about them can be cancelled, and whatever becomes of the rest they are closed.
        var images = tabs.OfType<ImageDocumentViewModel>().Where(host.Images.Items.Contains).ToArray();
        var closesActiveImage = images.Contains(host.Images.Active);
        foreach (var image in images) { CloseImage(image); closed++; }
        foreach (var document in tabs.OfType<EditorViewModel>())
        {
            if (!host.Documents.Contains(document)) continue;
            if (!await CloseDocumentAsync(document)) break;
            closed++;
        }
        if (closesActiveImage && host.ActiveDocument is null && host.Images.Active is null) host.ActivateRecentTab();
        host.Status = closed == 1 ? "Closed 1 tab" : $"Closed {closed} tabs";
    }

    /// <summary>Tears down an open document removed by an undone workspace edit without touching the document store.</summary>
    public async Task UntrackAndDisposeDocumentAsync(EditorViewModel document)
    {
        if (host.Designer.SourcePath == document.State.Path) await host.Designer.CloseAsync();
        document.State.ContentChanged -= OnDocumentContentChanged;
        document.Dispose(); host.Documents.Remove(document); host.XamlAnalysis.UntrackDocument(document.State);
    }

    /// <param name="asIs">Leaves out formatting, clean-up and the whitespace rules.</param>
    public async Task<bool> SaveDocumentAsync(EditorViewModel doc, bool asIs = false)
    {
        if (doc.IsReadOnly) { host.Status = "Generated source snapshots are read-only"; return !doc.State.IsDirty; }
        // Preparing may switch the encoding to the .editorconfig charset; it only sticks once the file is written in it.
        var encoding = doc.State.Encoding;
        var written = false;
        try
        {
            host.Messenger.Send(new DocumentSavingMessage(doc.State));
            var note = asIs ? "" : await host.PrepareSaveAsync(doc);
            await host.Store.SaveAsync(doc.State);
            written = true;
            host.Messenger.Send(new DocumentSavedMessage(doc.State));
            host.XamlAnalysis.RequestKeepingResults();
            host.Status = doc.State.IsDirty ? "The document changed while saving. Save again to include the latest edits." : "Saved " + doc.State.Name + (note.Length == 0 ? "" : ". " + note);
            return !doc.State.IsDirty;
        }
        catch (ExternalFileChangedException)
        {
            if (!await host.Dialogs.ConfirmAsync("File changed outside WpfStudio", $"Overwrite the external changes to {doc.State.Name} with the editor content?")) return false;
            await host.Store.SaveAsync(doc.State, true);
            written = true;
            host.Messenger.Send(new DocumentSavedMessage(doc.State));
            host.XamlAnalysis.RequestKeepingResults();
            if (doc.State.IsDirty) host.Status = "The document changed while saving. Save again to include the latest edits.";
            return !doc.State.IsDirty;
        }
        catch (Exception ex) { await host.Dialogs.ShowErrorAsync("Save failed", ex.Message); return false; }
        finally { if (!written) doc.State.Encoding = encoding; }
    }

    public async Task<bool> SaveAllDocumentsAsync()
    {
        foreach (var doc in host.Documents.Where(d => d.State.IsDirty || d.State.DiskHash == null).ToArray())
            if (!await SaveDocumentAsync(doc)) return false;
        if (host.Documents.Any(d => d.State.IsDirty)) { host.Status = "Documents changed while saving. Save again before building or debugging."; return false; }
        return true;
    }

    public async Task ReloadActiveDocumentAsync()
    {
        if (host.ActiveDocument == null) return;
        if (host.ActiveDocument.State.IsDirty && !await host.Dialogs.ConfirmAsync("Reload document", "Discard editor changes and reload this file from disk?")) return;
        await host.Store.ReloadAsync(host.ActiveDocument.State);
        host.ExternalChanges.Forget(host.ActiveDocument);
    }

    public async Task<DocumentState?> PrefetchDocumentAsync(string path, CancellationToken token)
    {
        if (FileTypes.For(path).Opening != FileOpening.Text) return null;
        // Failures are reported when the tab itself is opened.
        try { return await Task.Run(() => host.Store.OpenAsync(path, token)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { return null; }
    }

    public async Task RecoverPreviousSessionAsync()
    {
        var recovered = await host.Store.ReadRecoveryAsync();
        if (recovered.Count > 0 && await host.Dialogs.ConfirmAsync("Recover unsaved work", $"Recover {recovered.Count} unsaved document(s) from the previous session?"))
        {
            foreach (var item in recovered)
                await host.GuardAsync(async () =>
                {
                    var state = File.Exists(item.Path) ? await host.Store.OpenAsync(item.Path) : host.Store.Create(item.Path);
                    state.Content = item.Content;
                    AddDocument(state);
                });
        }
        else foreach (var item in recovered) await host.Store.DeleteRecoveryAsync(item.Path);
    }

    public void StartRecoveryLoop(CancellationToken token) => _recoveryLoop = RecoveryLoopAsync(token);

    public async Task StopRecoveryLoopAsync()
    {
        if (_recoveryLoop != null) await _recoveryLoop;
    }

    public void DisposeAllDocuments()
    {
        foreach (var document in host.Documents)
        {
            document.State.ContentChanged -= OnDocumentContentChanged;
            document.Dispose();
        }
    }

    private async Task RecoveryLoopAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        // A failed tick must not end the loop: one locked record or a full disk would otherwise leave every later edit without a recovery copy.
        // The failure is reported once, and again only after a tick has succeeded in between.
        var failing = false;
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                try { await host.Store.WriteRecoveryAsync(token); failing = false; }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (failing) continue;
                    failing = true;
                    host.Logger.LogError(ex, "Recovery persistence failed");
                    host.Dispatcher.Post(() => host.AppendOutput("Recovery: " + ex.Message));
                }
            }
        }
        catch (OperationCanceledException) { }
    }
}
