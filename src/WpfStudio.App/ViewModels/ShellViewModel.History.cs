using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WpfStudio.App.Features.History;
using WpfStudio.Contracts;
using WpfStudio.Core.History;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Local history: every version of a workspace's files that WpfStudio saw, kept in the data folder, with an overlay to
/// compare and restore them. Capturing lives in <see cref="LocalHistoryCapture"/>, the overlay in <see cref="LocalHistoryViewModel"/>.
/// </summary>
public sealed partial class ShellViewModel : ILocalHistoryHost
{
    private LocalHistoryCapture _historyCapture = null!;

    /// <summary>The local history overlay.</summary>
    public LocalHistoryViewModel History { get; private set; } = null!;
    public bool IsLocalHistoryOpen => History.IsOpen;

    private void InitializeHistory()
    {
        _historyCapture = new(Documents, _store, _edits, ExternalChanges, Messenger, _dispatcher, Path.Combine(_paths.DataDirectory, "history"),
            message =>
            {
                Status = message;
                AppendOutput(message);
            }, _lifetime.Token);
        History = new(this, _historyCapture);
        Features.Git.BeforeDiscard = KeepBeforeGitDiscardAsync;
        // The designer's native preview draws above WPF content; it hides while any overlay is open. Another overlay
        // closing must not bring it back over this one.
        Designer.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Designer.IsOverlayOpen) && History.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
        };
    }

    /// <summary>
    /// Git is about to overwrite or remove these files (a discard of files or lines, or a hard reset): their text on disk is
    /// kept in the local history first, labelled, so the discard can be undone from there. Keeping them never stops the
    /// discard: when a file cannot be read or the history is slow, Git goes ahead and the status line and Output say so.
    /// The copy keeps the file's encoding, so restoring it writes the same bytes. It is listed even when the file was just
    /// saved with the same text; only the same discard copy twice in a row adds nothing.
    /// </summary>
    private async Task KeepBeforeGitDiscardAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        if (_historyCapture.Recorder is not { } recorder) return;
        var keeping = recorder.RunAsync(async (store, token) =>
        {
            var missed = 0;
            foreach (var path in paths)
            {
                try
                {
                    var file = new FileInfo(path);
                    if (store.RelativePath(path) is null || !file.Exists || file.Length > store.Limits.MaxFileBytes) continue;
                    byte[] bytes;
                    // Shared, as the history's own reads are: another program may be writing the file at this moment.
                    await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous))
                    {
                        bytes = new byte[stream.Length];
                        await stream.ReadExactlyAsync(bytes, token);
                    }
                    var (text, encoding) = Core.Text.TextEncoding.Decode(bytes);
                    await store.AddAsync(path, text, LocalHistoryReason.BeforeDiscard, label: "Before Git discard", cancellationToken: token, encoding: encoding);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    missed++;
                }
            }
            return missed;
        });
        string? problem;
        try
        {
            problem = await keeping.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken) is var missed and > 0 ? $"{missed} file(s) could not be read" : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TimeoutException)
        {
            problem = "the local history took too long";
        }
        catch (Exception exception)
        {
            problem = exception.Message;
        }
        if (problem is null) return;
        var message = $"Local history kept no copy of some files before the Git discard: {problem}.";
        Status = message;
        AppendOutput(message);
    }

    /// <summary>
    /// Waits, briefly, for the versions still queued to be written. The shell calls this as it closes: the edits the user
    /// just discarded were queued a moment ago, and the process ends as soon as the shell is gone.
    /// </summary>
    private async Task FinishHistoryAsync()
    {
        try
        {
            await _historyCapture.StoppedAsync().WaitAsync(TimeSpan.FromSeconds(6));
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Local history did not finish writing before WpfStudio closed");
        }
    }

    /// <summary>File › Local history…: the versions of the active file.</summary>
    [RelayCommand]
    private Task LocalHistoryForFileAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { } document)
        {
            Status = "Open a file to see its local history";
            return;
        }
        await History.ShowFileAsync(document.State.Path);
    });

    /// <summary>Recent versions of every file in the workspace, deleted files included.</summary>
    [RelayCommand]
    private Task LocalHistoryForWorkspaceAsync() => GuardAsync(History.ShowWorkspaceAsync);

    [RelayCommand]
    private Task PutLocalHistoryLabelAsync() => History.PutLabelAsync();

    IUserDialogService ILocalHistoryHost.Dialogs => _dialogs;
    IClipboardService ILocalHistoryHost.Clipboard => _clipboard;
    IDesktopService ILocalHistoryHost.Desktop => _desktop;
    Task ILocalHistoryHost.GuardAsync(Func<Task> action) => GuardAsync(action);
    void ILocalHistoryHost.ReportStatus(string status) => Status = status;
    Task ILocalHistoryHost.OpenDocumentAsync(string path) => OpenDocumentAsync(path);
    string? ILocalHistoryHost.EditorText(string path) => FindOpenDocument(path)?.State.Content;

    IReadOnlyList<(string Path, string Text, Encoding Encoding)> ILocalHistoryHost.UnsavedDocuments() =>
        [.. Documents.Where(document => !document.IsReadOnly && document.State.IsDirty).Select(document => (document.State.Path, document.State.Content, document.State.Encoding))];

    async Task<bool> ILocalHistoryHost.ReplaceEditorTextAsync(string path, string text)
    {
        await OpenDocumentAsync(path);
        if (FindOpenDocument(path) is not { } document)
        {
            Status = "The file could not be opened";
            return false;
        }
        if (document.IsReadOnly)
        {
            Status = "This file is read-only";
            return false;
        }
        if (document.State.Content == text)
        {
            Status = $"{document.State.Name} already has this text";
            return false;
        }
        _historyCapture.Recorder?.Record(document.State.Path, document.State.Content, LocalHistoryReason.BeforeRestore, encoding: document.State.Encoding);
        ActiveDocument = document;
        // The editor applies a new document text as one replacement of the part that differs, so Ctrl+Z takes it back.
        document.State.Content = text;
        return true;
    }

    void ILocalHistoryHost.LocalHistoryOpenChanged()
    {
        OnPropertyChanged(nameof(IsLocalHistoryOpen));
        if (History.IsOpen) Designer.IsOverlayOpen = true;
        else UpdateDesignerOverlay();
    }

    private EditorViewModel? FindOpenDocument(string path) =>
        Documents.FirstOrDefault(document => document.State.Path.Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
}
