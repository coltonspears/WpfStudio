using System.IO;
using Microsoft.VisualStudio.Extensibility.Hosting;
using Microsoft.VisualStudio.Extensibility.Shell.FileDialog;
using Microsoft.VisualStudio.RpcContracts.Notifications;
using Microsoft.VisualStudio.RpcContracts.ProgressReporting;
using Microsoft.VisualStudio.RpcContracts.RemoteUI;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;
using Task = System.Threading.Tasks.Task;
using ToolWindow = Microsoft.VisualStudio.Extensibility.ToolWindows.ToolWindow;

namespace WpfStudio.Extensions.Host.NewModel.Windows;

/// <summary>
/// Shows the questions, dialogs and tool windows of extensions.
/// </summary>
/// <param name="dialogs">WpfStudio's dialogs.</param>
/// <param name="files">Asks for files.</param>
/// <param name="panes">WpfStudio's panes.</param>
/// <param name="status">The status bar.</param>
/// <param name="windows">The tool windows of extensions.</param>
internal sealed class ShellFeatures(IIdeDialogs dialogs, IFileDialogService files, IIdePanes panes, IIdeStatus status, ToolWindowTable windows) : IShellServices
{
    /// <inheritdoc/>
    public async Task<int> AskAsync(Question question, CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        return dialogs.Ask(Translate(question));
    }

    /// <inheritdoc/>
    public async Task<string?> AskTextAsync(Question question, string text, CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        return dialogs.AskText(Translate(question with { Buttons = ["OK", "Cancel"] }), text);
    }

    /// <inheritdoc/>
    public async Task<DialogResult> ShowDialogAsync(IRemoteUserControl content, string? title, DialogOption options, CancellationToken cancellationToken = default)
    {
        using (content)
        {
            var view = await RemoteView.MakeAsync(content, cancellationToken);
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            var results = ResultsOf(options.Buttons);
            var answer = dialogs.Ask(new IdeQuestion(title ?? "", "", InfoBarKind.Information, [.. results.Select(result => result.ToString())], Math.Max(0, results.IndexOf(options.DefaultButton)))
            {
                Content = view
            });

            return answer >= 0 ? results[answer] : DialogResult.None;
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>?> PickFilesAsync(FileDialogOptions options, FileChoice choice, CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        var title = options.Title ?? "";
        var filter = FilterOf(options.Filters);
        IReadOnlyList<string> chosen = choice switch
        {
            FileChoice.OpenMany => await files.OpenFilesAsync(title, filter, options.InitialDirectory),
            FileChoice.Save     => OneOrNone(await files.SaveFileAsync(title, filter, Path.Combine(options.InitialDirectory ?? "", options.InitialFileName ?? ""))),
            _                   => OneOrNone(await files.OpenFileAsync(title, filter, options.InitialDirectory))
        };

        return chosen.Count > 0 ? chosen : null;
    }

    /// <inheritdoc/>
    public async Task<string?> PickFolderAsync(FolderDialogOptions options, CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        return await files.OpenFolderAsync(options.Title ?? "", options.InitialDirectory);
    }

    /// <inheritdoc/>
    public async Task ShowToolWindowAsync(Type toolWindow, CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        panes.Show(windows.Get(toolWindow).Id);
    }

    /// <inheritdoc/>
    public async Task HideToolWindowAsync(Type toolWindow, CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        panes.Close(windows.Get(toolWindow).Id);
    }

    /// <inheritdoc/>
    public ToolWindow? FindToolWindow(Type toolWindow) => windows.Find(toolWindow)?.Window;

    /// <inheritdoc/>
    public Task<IProgressView> BeginProgressAsync(string title, ProgressReporterOptions options, CancellationToken cancellationToken = default) =>
        Task.FromResult<IProgressView>(new ProgressView(status.Begin(title)));

    private static IReadOnlyList<string> OneOrNone(string? file) => file is null ? [] : [file];

    private static string FilterOf(DialogFilters? filters)
    {
        if (filters is null or { Filters.Count: 0 })
        {
            return "All files|*.*";
        }

        // The dialog begins with the first.
        var ordered = filters.Filters.Skip(filters.DefaultFilterIndex).Concat(filters.Filters.Take(filters.DefaultFilterIndex));

        return string.Join('|', ordered.Select(filter => $"{filter.DisplayValue}|{string.Join(';', filter.Filters)}"));
    }

    private static IdeQuestion Translate(Question question) => new(question.Title, question.Text, KindOf(question.Icon), question.Buttons, question.DefaultButton);

    // The icons of the prompts that extensions choose from have these words in their names.
    private static InfoBarKind KindOf(string icon)
    {
        if (icon.Contains("Error", StringComparison.Ordinal))
        {
            return InfoBarKind.Error;
        }

        return icon.Contains("Warning", StringComparison.Ordinal) ? InfoBarKind.Warning : InfoBarKind.Information;
    }

    private static List<DialogResult> ResultsOf(DialogButton buttons) => buttons switch
    {
        DialogButton.OK       => [DialogResult.OK],
        DialogButton.OKCancel => [DialogResult.OK, DialogResult.Cancel],
        _                     => [DialogResult.Close]
    };
}
