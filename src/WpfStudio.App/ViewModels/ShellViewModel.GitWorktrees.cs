using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Git;

namespace WpfStudio.App.ViewModels;

/// <summary>Git worktrees: the palette entry, and what the Worktrees section of the Git pane asks of the shell.</summary>
public sealed partial class ShellViewModel : IGitWorktreeShell
{
    /// <summary>Opens the Git pane on its Branches tab, where the Worktrees section is.</summary>
    [RelayCommand]
    private Task OpenGitWorktreesAsync() => GuardAsync(async () =>
    {
        await OpenGitCommand.ExecuteAsync(null);
        Features.Git.SelectedTab = GitViewModel.BranchesTab;
    });

    string? IGitWorktreeShell.WorkspacePath => Workspace?.Path;

    Task IGitWorktreeShell.OpenWorktreeHereAsync(string workspacePath) => GuardAsync(() => OpenAndLoadBehindAsync(workspacePath));

    /// <summary>
    /// Starts this program again with the workspace as its argument, which it opens as it starts. Run through the dotnet host (a
    /// development build), the host is the program and the application's own file goes first.
    /// </summary>
    void IGitWorktreeShell.OpenWorktreeInNewWindow(string workspacePath)
    {
        var program = Environment.ProcessPath ?? throw new InvalidOperationException("WpfStudio could not find its own program file to start another window.");
        var start = new ProcessStartInfo(program) { WorkingDirectory = Path.GetDirectoryName(workspacePath) ?? "" };
        if (Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase) && Environment.GetCommandLineArgs() is [var entry, ..]
            && entry.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(entry);
        start.ArgumentList.Add(workspacePath);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Another WpfStudio window could not start.");
    }

    bool IGitWorktreeShell.CopyWorktreeText(string text) => _clipboard.TrySetText(text);

    Task<string?> IGitWorktreeShell.BrowseWorktreeFolderAsync(string? initialDirectory) => _files.OpenFolderAsync("Choose an empty folder for the worktree", initialDirectory);
}
