using System.ComponentModel;
using System.IO;
using Microsoft.Extensions.Logging;
using WpfStudio.App.Features.TypeFiles;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Wpf;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Code > Move type to its own file, Rename file to match type, and Sync namespaces with folders. Each is worked out by the language
/// worker and shown in the change review; nothing is written before the review is accepted.
/// </summary>
public sealed partial class ShellViewModel
{
    /// <summary>How long the caret rests before the worker is asked what the type-file commands can do there.</summary>
    private static readonly TimeSpan TypeFileOfferDelay = TimeSpan.FromMilliseconds(250);

    private TypeFileSyncViewModel? _typeFileSync;
    /// <summary>What the worker last said the type-file commands can do, for which file and version.</summary>
    private (string Path, long Version, TypeFileOffer Offer)? _typeFileOffer;
    private bool _typeFilesWatching;
    private EditorViewModel? _typeFileEditor;
    private CancellationTokenSource? _typeFileRefresh;

    /// <summary>The Sync namespaces form. Its overlay is built the first time it opens.</summary>
    public TypeFileSyncViewModel TypeFileSync => _typeFileSync ??= CreateTypeFileSync();

    private TypeFileSyncViewModel CreateTypeFileSync()
    {
        var form = new TypeFileSyncViewModel();
        // The form is an overlay like the others, which the designer's native preview must not cover.
        form.OpenChanged += () =>
        {
            UpdateDesignerOverlay();
            if (form.IsOpen) Designer.IsOverlayOpen = true;
        };
        return form;
    }

    // ------------------------------------------------------------------ When the commands apply

    private bool CanMoveTypeToFile() => CurrentTypeFileOffer()?.CanMove == true;
    private bool CanRenameFileToType() => CurrentTypeFileOffer()?.CanRename == true;

    private bool CanSyncNamespaces()
    {
        WatchTypeFiles();
        return HasWorkspace;
    }

    /// <summary>The offer for the active document as it is now; null while none has arrived for this version.</summary>
    private TypeFileOffer? CurrentTypeFileOffer()
    {
        WatchTypeFiles();
        return _typeFileOffer is { } known && ActiveDocument is { IsReadOnly: false } editor
            && known.Path.Equals(editor.State.Path, StringComparison.OrdinalIgnoreCase) && known.Version == editor.State.Version ? known.Offer : null;
    }

    /// <summary>
    /// Starts following the active document the first time a command asks whether it applies, so nothing of this runs at startup
    /// before a menu or the palette is shown.
    /// </summary>
    private void WatchTypeFiles()
    {
        if (_typeFilesWatching || _disposed) return;
        _typeFilesWatching = true;
        PropertyChanged += TypeFileShellChanged;
        FollowTypeFileEditor(ActiveDocument);
    }

    private void TypeFileShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ActiveDocument)) FollowTypeFileEditor(ActiveDocument);
        else if (args.PropertyName == nameof(Workspace))
        {
            SyncNamespacesCommand.NotifyCanExecuteChanged();
            ScheduleTypeFileOffer();
        }
    }

    private void FollowTypeFileEditor(EditorViewModel? editor)
    {
        if (_typeFileEditor is { } previous) previous.State.PropertyChanged -= TypeFileStateChanged;
        _typeFileEditor = editor;
        if (editor is not null) editor.State.PropertyChanged += TypeFileStateChanged;
        ScheduleTypeFileOffer();
    }

    private void TypeFileStateChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(DocumentState.CaretOffset) or nameof(DocumentState.Content)) ScheduleTypeFileOffer();
    }

    private void ScheduleTypeFileOffer()
    {
        _typeFileRefresh?.Cancel();
        _typeFileRefresh?.Dispose();
        _typeFileRefresh = null;
        // What applied at the old caret may not apply at the new one: the commands stay off until the worker answers again.
        _typeFileOffer = null;
        NotifyTypeFileCommands();
        if (_disposed || !IsTypeFileCandidate(ActiveDocument)) return;
        _typeFileRefresh = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        RefreshTypeFileOfferAsync(TypeFileOfferDelay, _typeFileRefresh.Token).Forget(ReportBackgroundFault);
    }

    private static bool IsTypeFileCandidate(EditorViewModel? editor) => editor is { IsReadOnly: false } && editor.State.Extension == ".cs";

    /// <summary>Asks the worker what the type-file commands can do at the caret of the active document. Tests call it without the delay.</summary>
    internal async Task RefreshTypeFileOfferAsync(TimeSpan delay = default, CancellationToken cancellationToken = default)
    {
        if (delay > TimeSpan.Zero) await Task.Delay(delay, cancellationToken);
        if (ActiveDocument is not { } editor || !IsTypeFileCandidate(editor) || !_workspace.IsConnected) return;
        var state = editor.State;
        try
        {
            await editor.SyncAsync(cancellationToken);
            var version = state.Version;
            var offer = await _workspace.GetTypeFileOfferAsync(new(state.Path, state.CaretOffset, version), cancellationToken);
            if (cancellationToken.IsCancellationRequested || !ReferenceEquals(ActiveDocument, editor)) return;
            _typeFileOffer = (state.Path, version, offer);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Asked on every caret move: a worker that cannot answer just leaves the commands off, as they were.
            _logger.LogDebug(exception, "The type-file commands could not be offered");
            _typeFileOffer = null;
        }
        NotifyTypeFileCommands();
    }

    private void NotifyTypeFileCommands()
    {
        MoveTypeToFileCommand.NotifyCanExecuteChanged();
        RenameFileToTypeCommand.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ The commands

    /// <summary>Moves the type at the caret to a file named after it, beside this one, through the change review.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(CanMoveTypeToFile))]
    private Task MoveTypeToFileAsync() => GuardAsync(async () =>
    {
        if (await TypeFileRequestAsync() is not { } request) return;
        var result = await _workspace.MoveTypeToFileAsync(request, _lifetime.Token);
        await ReviewTypeFileResultAsync(request.Path, result, "Move type to its own file");
    });

    /// <summary>Renames the file after the one type it declares, through the change review.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(CanRenameFileToType))]
    private Task RenameFileToTypeAsync() => GuardAsync(async () =>
    {
        if (await TypeFileRequestAsync() is not { } request) return;
        var result = await _workspace.RenameFileToTypeAsync(request, _lifetime.Token);
        await ReviewTypeFileResultAsync(request.Path, result, "Rename file to match type");
    });

    /// <summary>Opens the Sync namespaces form; Preview there works the change out and shows it in the change review.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(CanSyncNamespaces))]
    private Task SyncNamespacesAsync() => GuardAsync(async () =>
    {
        if (!_workspace.IsConnected)
        {
            Status = "The language worker is not running, so namespaces cannot be worked out. Open a solution first.";
            return;
        }
        var path = ActiveDocument?.State.Path;
        var project = ProjectDiscovery.OwningProject(Projects, path);
        if (await TypeFileSync.ShowAsync(path, project?.ProjectPath, project?.Name) is not { } request) return;
        await SyncNamespacesWithAsync(request);
    });

    /// <summary>Works out and reviews the namespace sync the form asked for. Tests call it with a request of their own.</summary>
    internal async Task SyncNamespacesWithAsync(TypeFileSyncRequest request)
    {
        Status = "Working out namespaces…";
        // Every open buffer counts: a moved type may be used in any of them, and an open XAML file stands in for its file.
        if (ActiveDocument is { } editor) await SynchronizeSymbolBuffersAsync(editor);
        else if (await _workspace.ReconcileNameProjectionsAsync(OpenLanguageBuffers(), _lifetime.Token) is { Accepted: false } refused)
            throw new InvalidOperationException(refused.Status ?? "Editor buffers could not be synchronized.");
        if (request.UpdateXaml) request = request with { XamlOverlays = SymbolXamlOverlays() };
        var result = await _workspace.SyncNamespacesAsync(request, _lifetime.Token);
        await ReviewTypeFileResultAsync(request.Path, result, "Sync namespaces with folders");
    }

    /// <summary>The active C# document, brought up to date in the worker, and the caret in it; null with the reason in the status bar.</summary>
    private async Task<TypeFileRequest?> TypeFileRequestAsync()
    {
        if (ActiveDocument is not { } editor || !IsTypeFileCandidate(editor))
        {
            Status = "Open a C# file and put the caret in a type first.";
            return null;
        }
        if (!_workspace.IsConnected)
        {
            Status = "The language worker is not running. Open the solution the file belongs to first.";
            return null;
        }
        await editor.SyncAsync(_lifetime.Token);
        var state = editor.State;
        return new(state.Path, state.CaretOffset, state.Version);
    }

    /// <summary>Shows a worker result in the change review and applies it once accepted; a refusal goes to the status bar.</summary>
    private async Task ReviewTypeFileResultAsync(string? sourcePath, TypeFileEditResult result, string title)
    {
        if (result.Error is { } error)
        {
            Status = error;
            return;
        }
        var summary = result.Summary ?? title;
        if (result.IsRename)
        {
            await RenameTypeFileAsync(result.RenameFrom!, result.RenameTo!, summary);
            return;
        }
        if (result.Edit is not { } edit)
        {
            Status = "Nothing to change.";
            return;
        }
        var encoding = sourcePath is null ? null : _store.Find(sourcePath)?.Encoding;
        if (!await ReviewAndApplyAsync(summary, edit))
        {
            Status = "Nothing was changed.";
            return;
        }
        // A new file is written the way the file it came from was: the same encoding, byte order mark included.
        if (encoding is not null)
            foreach (var created in edit.Documents.Where(document => document.Create))
                if (_store.Find(created.Path) is { } document) document.Encoding = encoding;
        Status = summary + (edit.Documents.Any(document => document.Create) ? ". Save the new file to keep it." : "");
    }

    /// <summary>
    /// Renames a file after review. The review shows the file leaving its old name and arriving under the new one, and the project
    /// file's change when it lists the file by name. Once accepted the file moves on disk, its tab follows, and the project file is saved.
    /// </summary>
    private async Task RenameTypeFileAsync(string from, string to, string summary)
    {
        var plan = FileMoves.Rename(from, Path.GetFileName(to), isDirectory: false, FileProbe.Disk);
        if (plan.Problem is { } problem)
        {
            Status = problem;
            return;
        }
        var project = ProjectDiscovery.OwningProject(Projects, from);
        FileChange? projectChange = null;
        var notes = "";
        if (project is not null)
        {
            var editor = new ProjectFileEditor(project.ProjectPath, await ((ISolutionExplorerFileHost)this).ReadProjectFileAsync(project.ProjectPath));
            foreach (var move in plan.Moves) projectChange = editor.RenameItems(move.Source, move.Destination) ?? projectChange;
            notes = string.Join(Environment.NewLine, editor.Notes);
        }
        var changes = new List<FileChange>();
        foreach (var move in plan.Moves)
        {
            var text = _store.Find(move.Source)?.Content ?? await File.ReadAllTextAsync(move.Source, _lifetime.Token);
            changes.Add(new(move.Source, text, "", $"Renamed to {Path.GetFileName(move.Destination)}"));
            changes.Add(new(move.Destination, "", text, $"Renamed from {Path.GetFileName(move.Source)}"));
        }
        if (projectChange is not null) changes.Add(projectChange);
        var renamed = false;
        await _verifiedEdits.ReleasingOpenedTargetsAsync(projectChange is null ? [] : [projectChange.Path], async () =>
        {
            if (!await PreviewAsync(summary, changes, notes)) return;
            var done = FileTransfers.Apply(plan, copy: false, new WorkspaceBoundary([Path.GetDirectoryName(from)]));
            // Tabs follow at once, before the file watcher can report their old paths as deleted.
            await ((ISolutionExplorerFileHost)this).FollowMovesAsync(done);
            renamed = true;
            if (projectChange is null) return;
            try
            {
                await _edits.ApplyAsync([projectChange], _lifetime.Token);
                await SaveChangedFileAsync(projectChange.Path);
            }
            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                // The project file still names the old path, so the file goes back to it.
                var back = FileTransfers.Apply(new FileMovePlan(done.Reverse().Select(move => new FileMove(move.Destination, move.Source, move.IsDirectory)).ToArray(), []),
                    copy: false, new WorkspaceBoundary([Path.GetDirectoryName(from)]));
                await ((ISolutionExplorerFileHost)this).FollowMovesAsync(back);
                throw new IOException($"{failure.Message} The file keeps its old name.", failure);
            }
        });
        if (renamed) ((ISolutionExplorerFileHost)this).ProjectFilesChanged(summary);
        else Status = "Nothing was renamed.";
    }
}
