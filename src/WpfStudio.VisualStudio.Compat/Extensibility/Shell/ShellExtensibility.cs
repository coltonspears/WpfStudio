using Microsoft.VisualStudio.Extensibility.Hosting;
using Microsoft.VisualStudio.Extensibility.Shell.FileDialog;
using Microsoft.VisualStudio.Extensibility.ToolWindows;
using Microsoft.VisualStudio.RpcContracts.Notifications;
using Microsoft.VisualStudio.RpcContracts.ProgressReporting;
using Microsoft.VisualStudio.RpcContracts.RemoteUI;

namespace Microsoft.VisualStudio.Extensibility.Shell;

/// <summary>
/// Questions, dialogs and tool windows.
/// </summary>
public class ShellExtensibility : ExtensibilityPoint
{
    private readonly IShellServices _shell;

    internal ShellExtensibility(IShellServices shell)
    {
        _shell = shell;
    }

    public async Task<TResult> ShowPromptAsync<TResult>(string message, PromptOptions<TResult> options, CancellationToken cancellationToken)
        where TResult : struct
    {
        var question = QuestionOf(message, options) with
        {
            Buttons = [.. options.Choices.Select(choice => choice.Key.Text)],
            DefaultButton = options.DefaultChoiceIndex
        };
        var answer = await _shell.AskAsync(question, cancellationToken);

        return answer >= 0 && answer < options.Choices.Count ? options.Choices[answer].Value : options.DismissedReturns;
    }

    public Task<string> ShowPromptAsync(string message, InputPromptOptions options, CancellationToken cancellationToken) =>
        _shell.AskTextAsync(QuestionOf(message, options), options.DefaultText ?? "", cancellationToken);

    public Task<DialogResult> ShowDialogAsync(IRemoteUserControl content, CancellationToken cancellationToken) =>
        ShowDialogAsync(content, null, DialogOption.Close, cancellationToken);

    public Task<DialogResult> ShowDialogAsync(IRemoteUserControl content, DialogOption options, CancellationToken cancellationToken) =>
        ShowDialogAsync(content, null, options, cancellationToken);

    public Task<DialogResult> ShowDialogAsync(IRemoteUserControl content, string title, CancellationToken cancellationToken) =>
        ShowDialogAsync(content, title, DialogOption.Close, cancellationToken);

    public Task<DialogResult> ShowDialogAsync(IRemoteUserControl content, string title, DialogOption options, CancellationToken cancellationToken) =>
        _shell.ShowDialogAsync(content, title, options, cancellationToken);

    public async Task<string> ShowOpenFileDialogAsync(FileDialogOptions options, CancellationToken cancellationToken) =>
        (await _shell.PickFilesAsync(options, FileChoice.OpenOne, cancellationToken))?.FirstOrDefault();

    public Task<IReadOnlyList<string>> ShowOpenMultipleFilesDialogAsync(FileDialogOptions options, CancellationToken cancellationToken) =>
        _shell.PickFilesAsync(options, FileChoice.OpenMany, cancellationToken);

    public async Task<string> ShowSaveAsFileDialogAsync(FileDialogOptions options, CancellationToken cancellationToken) =>
        (await _shell.PickFilesAsync(options, FileChoice.Save, cancellationToken))?.FirstOrDefault();

    public Task<string> ShowOpenFolderDialogAsync(FolderDialogOptions options, CancellationToken cancellationToken) => _shell.PickFolderAsync(options, cancellationToken);

    public Task<ProgressReporter> StartProgressReportingAsync(string workDisplayName, CancellationToken cancellationToken) =>
        StartProgressReportingAsync(workDisplayName, new ProgressReporterOptions(isWorkCancellable: false), cancellationToken);

    public async Task<ProgressReporter> StartProgressReportingAsync(string workDisplayName, ProgressReporterOptions options, CancellationToken cancellationToken) =>
        new(await _shell.BeginProgressAsync(workDisplayName, options, cancellationToken), workDisplayName);

    public Task ShowToolWindowAsync<T>(bool activate, CancellationToken cancellationToken)
        where T : ToolWindow =>
        _shell.ShowToolWindowAsync(typeof(T), cancellationToken);

    public Task HideToolWindowAsync<T>(CancellationToken cancellationToken)
        where T : ToolWindow =>
        _shell.HideToolWindowAsync(typeof(T), cancellationToken);

    public ToolWindow GetToolWindow<T>()
        where T : ToolWindow =>
        _shell.FindToolWindow(typeof(T));

    private static Question QuestionOf(string message, PromptOptions options) => new(message, options.Title ?? "", options.Icon?.ToString() ?? "");
}
