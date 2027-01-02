using Microsoft.VisualStudio.Extensibility.Shell.FileDialog;
using Microsoft.VisualStudio.Extensibility.ToolWindows;
using Microsoft.VisualStudio.RpcContracts.Notifications;
using Microsoft.VisualStudio.RpcContracts.ProgressReporting;
using Microsoft.VisualStudio.RpcContracts.RemoteUI;

namespace Microsoft.VisualStudio.Extensibility.Hosting;

/// <summary>
/// Shows dialogs and tool windows.
/// </summary>
internal interface IShellServices
{
    /// <summary>
    /// Asks a question.
    /// </summary>
    /// <returns>The place of the button, or -1 when the question was closed.</returns>
    Task<int> AskAsync(Question question, CancellationToken cancellationToken);

    /// <summary>
    /// Asks for a text.
    /// </summary>
    /// <returns>The text, or null when the question was closed.</returns>
    Task<string> AskTextAsync(Question question, string text, CancellationToken cancellationToken);

    Task<DialogResult> ShowDialogAsync(IRemoteUserControl content, string title, DialogOption options, CancellationToken cancellationToken);

    /// <summary>
    /// Asks for files to open.
    /// </summary>
    /// <returns>The files, or null when nothing was chosen.</returns>
    Task<IReadOnlyList<string>> PickFilesAsync(FileDialogOptions options, FileChoice choice, CancellationToken cancellationToken);

    Task<string> PickFolderAsync(FolderDialogOptions options, CancellationToken cancellationToken);

    Task ShowToolWindowAsync(Type toolWindow, CancellationToken cancellationToken);

    Task HideToolWindowAsync(Type toolWindow, CancellationToken cancellationToken);

    ToolWindow FindToolWindow(Type toolWindow);

    /// <summary>
    /// Shows that something takes a while.
    /// </summary>
    /// <returns>Takes news, and ends it.</returns>
    Task<IProgressView> BeginProgressAsync(string title, ProgressReporterOptions options, CancellationToken cancellationToken);
}
