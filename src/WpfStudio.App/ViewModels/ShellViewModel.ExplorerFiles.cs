using System.IO;
using WpfStudio.App.Features.Packages;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The shell as the host of Solution Explorer's file and project commands: it moves tabs after a rename, closes them
/// after a delete, writes reviewed project file changes, renames a type through the language worker, and runs dotnet.
/// </summary>
public sealed partial class ShellViewModel : ISolutionExplorerFileHost
{
    /// <summary>Where Delete sends files. Tests put a fake in its place.</summary>
    internal IRecycleBin RecycleBin { get; set; } = new ShellRecycleBin();

    private void InitializeExplorerFiles()
    {
        Explorer.AttachFileOperations();
        InitializeFileNesting();
        // The form is an overlay like the others, which the designer's native preview must not cover.
        Explorer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SolutionExplorerViewModel.IsFormOpen)) return;
            UpdateDesignerOverlay();
            if (Explorer.IsFormOpen) Designer.IsOverlayOpen = true;
        };
    }

    IFileDialogService ISolutionExplorerFileHost.Files => _files;
    IRecycleBin ISolutionExplorerFileHost.RecycleBin => RecycleBin;
    string? ISolutionExplorerFileHost.SdkVersion => Workspace?.SdkVersion;
    bool ISolutionExplorerFileHost.IsDocumentModified(string path) => Documents.Any(document => document.State.Path.Equals(path, StringComparison.OrdinalIgnoreCase) && document.State.IsDirty);

    async Task<string> ISolutionExplorerFileHost.ReadProjectFileAsync(string projectPath)
    {
        if (_store.Find(projectPath) is { } existing)
        {
            if (existing.IsDirty) throw new InvalidOperationException($"{existing.Name} has unsaved edits. Save or undo them first, then try again.");
            if (await _store.IsExternallyChangedAsync(existing, _lifetime.Token))
            {
                if (Documents.Any(document => ReferenceEquals(document.State, existing))) throw new InvalidOperationException($"{existing.Name} changed on disk. Reload its tab first, then try again.");
                await _store.ReloadAsync(existing, _lifetime.Token);
            }
            return existing.Content;
        }
        // Read the way the store reads, so the reviewed change matches the text it is applied to; then let it go again.
        var opened = await _store.OpenAsync(projectPath, _lifetime.Token);
        var text = opened.Content;
        if (!Documents.Any(document => ReferenceEquals(document.State, opened))) _store.Close(opened);
        return text;
    }

    async Task<bool> ISolutionExplorerFileHost.ReviewAndApplyAsync(string title, IReadOnlyList<FileChange> changes, string notes, bool save, Func<Task<bool>>? beforeApply)
    {
        var applied = false;
        await _verifiedEdits.ReleasingOpenedTargetsAsync(changes.Select(change => change.Path), async () =>
        {
            if (!await PreviewAsync(title, changes, notes)) return;
            if (beforeApply is not null && !await beforeApply()) return;
            if (!save)
            {
                await ApplyChangesAsync(changes);
                applied = true;
                return;
            }
            // A project file is written at once and gets no tab of its own: the model reads it from disk.
            await _edits.ApplyAsync(changes, _lifetime.Token);
            var saved = new List<FileChange>();
            try
            {
                foreach (var change in changes)
                {
                    await SaveChangedFileAsync(change.Path);
                    saved.Add(change);
                }
            }
            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                // A buffer left holding a change that is not on disk would be refused by every later read, and a hidden one has no tab to fix it in.
                throw new IOException(failure.Message + " " + await RestoreUnsavedChangesAsync(changes, saved), failure);
            }
            applied = true;
        });
        return applied;
    }

    private async Task SaveChangedFileAsync(string path)
    {
        if (Documents.FirstOrDefault(document => document.State.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } open)
        {
            if (!await SaveDocumentAsync(open)) throw new IOException($"{open.State.Name} was not saved.");
        }
        else if (_store.Find(path) is { } hidden) await _store.SaveAsync(hidden, cancellationToken: _lifetime.Token);
    }

    /// <summary>Puts the buffers of a reviewed change back as they were, and writes back the files already saved. Says in words what state they are in.</summary>
    private async Task<string> RestoreUnsavedChangesAsync(IReadOnlyList<FileChange> changes, IReadOnlyList<FileChange> saved)
    {
        var names = string.Join(", ", changes.Select(change => Path.GetFileName(change.Path)));
        if (changes.All(change => change.Before == change.After)) return $"{names} did not change.";
        try
        {
            await _edits.UndoAsync(_lifetime.Token);
            foreach (var change in saved) await SaveChangedFileAsync(change.Path);
            return $"The change to {names} was undone.";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            AppendOutput($"Restoring {names}: {exception}");
            return $"The change to {names} could not be undone ({exception.Message}). Open {names} and check it.";
        }
    }

    /// <summary>How many workspace edits the last successful type rename applied: the symbol rename, and the x:Class edit when there was one.</summary>
    private int _typeRenameEdits;

    async Task<bool> ISolutionExplorerFileHost.RenameTypeAsync(string path, string typeName, string newName)
    {
        _typeRenameEdits = 0;
        var depth = _edits.UndoDepth;
        if (!await RenameTypeCoreAsync(path, typeName, newName)) return false;
        _typeRenameEdits = _edits.UndoDepth - depth;
        return true;
    }

    async Task<string?> ISolutionExplorerFileHost.UndoTypeRenameAsync()
    {
        try
        {
            for (; _typeRenameEdits > 0; _typeRenameEdits--) await _edits.UndoAsync(_lifetime.Token);
            return null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            AppendOutput("Undoing the type rename: " + exception);
            return exception.Message;
        }
    }

    private async Task<bool> RenameTypeCoreAsync(string path, string typeName, string newName)
    {
        if (!_workspace.IsConnected)
        {
            AppendOutput("Rename: the language worker is not running, so the type keeps its name.");
            return false;
        }
        if (XamlAnalysis.ProjectReloadRequired)
        {
            ScheduleProjectModelRefresh();
            AppendOutput("Rename: the project model is being refreshed, so the type keeps its name. Rename it with F2 once that has finished.");
            return false;
        }
        await OpenDocumentAsync(path);
        if (Documents.FirstOrDefault(document => document.State.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) is not { IsReadOnly: false } editor) return false;
        var offset = ItemNames.FindTypeDeclaration(editor.State.Content, typeName);
        if (offset < 0) return false;
        editor.Navigate(offset);
        await SynchronizeSymbolBuffersAsync(editor);
        var current = CaptureSymbolContext(editor);
        var state = editor.State;
        var result = await _workspace.RenameAsync(new(state.Path, offset, state.Version, newName, state.Content, editor.XamlProjectPath, SymbolXamlOverlays()), _lifetime.Token);
        if (!current()) throw new InvalidOperationException("The file changed while the rename was being worked out. Nothing was renamed; try again.");
        await PreviewSymbolRenameAsync(editor, result, current);
        if (ItemNames.FindTypeDeclaration(editor.State.Content, newName) < 0) return false;
        // A view's x:Class names its code-behind class; the worker's rename normally changes it, and if not, it is offered here.
        if (path.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase) && File.Exists(path[..^3])) await OfferXClassRenameAsync(path[..^3], typeName, newName);
        return true;
    }

    private Task OfferXClassRenameAsync(string xamlPath, string typeName, string newName) =>
        _verifiedEdits.ReleasingOpenedTargetsAsync([xamlPath], async () =>
        {
            var text = (_store.Find(xamlPath) ?? await _store.OpenAsync(xamlPath, _lifetime.Token)).Content;
            var match = System.Text.RegularExpressions.Regex.Match(text, @"x:Class\s*=\s*""(?<prefix>(?:[\w.]+\.)?)" + System.Text.RegularExpressions.Regex.Escape(typeName) + @"""");
            if (!match.Success) return;
            var prefix = match.Groups["prefix"];
            // Everything up to the class name, the new name, then the closing quote onwards.
            var after = string.Concat(text.AsSpan(0, prefix.Index + prefix.Length), newName, text.AsSpan(match.Index + match.Length - 1));
            var changes = new[] { new FileChange(xamlPath, text, after, $"x:Class names {newName}") };
            if (await PreviewAsync("Update x:Class", changes, "")) await ApplyChangesAsync(changes);
        });

    async Task ISolutionExplorerFileHost.FollowMovesAsync(IReadOnlyList<FileMove> moves)
    {
        var active = ActiveTab;
        var activePath = active?.ContentId;
        foreach (var document in Documents.ToArray())
        {
            if (FileMoves.Follow(document.State.Path, moves) is not { } target) continue;
            var (content, dirty, caret) = (document.State.Content, document.State.IsDirty, document.State.CaretOffset);
            // The file is opened at its new path first: when that fails, the old tab and its unsaved text stay as they are.
            if (!File.Exists(target)) continue;
            var state = _store.Find(target) ?? await _store.OpenAsync(target, _lifetime.Token);
            if (ReferenceEquals(document, active)) activePath = target;
            // The old path no longer exists, so its tab closes without a question; its text goes to the new one.
            await DocumentSessions.CloseDocumentAsync(document, discardChanges: true);
            if (dirty) state.Content = content;
            AddDocument(state);
            Documents.FirstOrDefault(open => ReferenceEquals(open.State, state))?.RestoreCaret(caret);
        }
        foreach (var image in Images.Items.ToArray())
        {
            if (FileMoves.Follow(image.FilePath, moves) is not { } target || !File.Exists(target)) continue;
            if (ReferenceEquals(image, active)) activePath = target;
            CloseImage(image);
            await Images.OpenAsync(target);
        }
        if (activePath is not null) ActivateTab(FindTab(activePath));
    }

    async Task ISolutionExplorerFileHost.CloseDocumentsAsync(IReadOnlyList<string> paths)
    {
        foreach (var document in Documents.Where(document => paths.Any(path => document.State.Path.Equals(path, StringComparison.OrdinalIgnoreCase) || FileMoves.IsUnder(document.State.Path, path))).ToArray())
            await DocumentSessions.CloseDocumentAsync(document, discardChanges: true);
        foreach (var image in Images.Items.Where(image => paths.Any(path => image.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase) || FileMoves.IsUnder(image.FilePath, path))).ToArray()) CloseImage(image);
    }

    async Task ISolutionExplorerFileHost.OpenAtAsync(string path, int offset)
    {
        await OpenDocumentAsync(path);
        Documents.FirstOrDefault(document => document.State.Path.Equals(path, StringComparison.OrdinalIgnoreCase))?.Navigate(offset);
    }

    void ISolutionExplorerFileHost.ProjectFilesChanged(string status)
    {
        Status = status;
        // The model and the worker read the projects again in the background; the tree shows the change already. This runs
        // even with automatic refresh off: the user changed the files here, so the model is expected to follow.
        RefreshProjectModelAsync(status: null).Forget(ReportBackgroundFault);
    }

    async Task<string> ISolutionExplorerFileHost.RunDotNetAsync(string title, IReadOnlyList<string> arguments, string workingDirectory, bool showOutput)
    {
        if (showOutput)
        {
            AppendOutput($"> dotnet {string.Join(' ', arguments.Select(argument => argument.Contains(' ', StringComparison.Ordinal) ? $"\"{argument}\"" : argument))}");
            ToolRequested?.Invoke(Workbenches.Output);
        }
        var result = await new PackageProcessRunner().RunAsync(workingDirectory, arguments, showOutput ? new Progress<string>(AppendOutput) : null, _lifetime.Token);
        if (result.ExitCode != 0)
        {
            var lines = result.Display.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            throw new InvalidOperationException($"{title} failed: {string.Join(" ", lines.TakeLast(3))}");
        }
        return result.Output;
    }

    Task ISolutionExplorerFileHost.ReloadWorkspaceAsync() => ReloadWhenFreeAsync();

    async Task<(IReadOnlyList<string> Sdks, IReadOnlyList<string> Runtimes)> ISolutionExplorerFileHost.ReadInventoryAsync(string directory)
    {
        var inventory = await WpfStudio.Workspace.Runtimes.RuntimeRequirements.ReadInventoryAsync(directory, _lifetime.Token);
        return (inventory.Sdks, inventory.Runtimes.Select(runtime => runtime.Version).ToArray());
    }

    async Task ISolutionExplorerFileHost.OpenTerminalAsync(string directory)
    {
        Terminal.WorkingDirectory = directory;
        ToolRequested?.Invoke(Workbenches.Terminal);
        await Terminal.NewSessionCommand.ExecuteAsync(null);
    }
}
