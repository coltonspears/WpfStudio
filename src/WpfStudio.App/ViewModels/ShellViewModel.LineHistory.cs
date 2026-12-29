using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Agents;
using WpfStudio.Core.Git;

namespace WpfStudio.App.ViewModels;

/// <summary>The commits that changed the selected lines, in the Git pane's history.</summary>
public sealed partial class ShellViewModel
{
    [RelayCommand]
    private Task ShowLineHistoryAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { } document)
        {
            Status = "Open a file to see how its lines came about";
            return;
        }
        if (document.GitBase is not { IsTracked: true, HeadText: { } committed } file)
        {
            Status = $"{Path.GetFileName(document.State.Path)} is in no commit yet, so its lines have no history";
            return;
        }
        var text = document.State.Content;
        int start = document.SelectionLength > 0 ? document.SelectionStart : document.State.CaretOffset;
        int length = document.SelectionLength;
        // Git counts the lines of its last commit, from which those in the editor may have moved.
        var (first, last) = await Task.Run(() =>
        {
            var lines = AgentPrompts.Lines(text, start, length);
            return GitLineLink.CommittedLines(committed, text, lines.Start, lines.End);
        });
        await OpenGitCommand.ExecuteAsync(null);
        if (!string.Equals(Features.Git.RepositoryRoot, file.Root, StringComparison.OrdinalIgnoreCase))
        {
            Status = $"{Path.GetFileName(document.State.Path)} belongs to another repository than the Git pane shows";
            return;
        }
        await Features.Git.CommitHistory.ShowLineHistoryAsync(file.RelativePath, first, last);
    });
}
