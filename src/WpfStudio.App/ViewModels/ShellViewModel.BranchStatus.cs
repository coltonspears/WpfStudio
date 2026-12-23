using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Git;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>The branch section of the status bar: what it asks of the shell, and its palette entries.</summary>
public sealed partial class ShellViewModel : IBranchStatusHost
{
    /// <summary>The branch shown in the status bar, and the popup to switch, create, stash and open worktrees.</summary>
    public BranchStatusViewModel BranchStatus { get; private set; } = null!;

    private void InitializeBranchStatus()
    {
        BranchStatus = new(Features.Git, Features.GitService, this);
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Workspace)) BranchStatus.WorkspaceChanged(Workspace?.Path);
        };
    }

    /// <summary>Opens the status bar's branch popup on its Branches, Stashes or Worktrees section.</summary>
    [RelayCommand]
    private void ShowBranchStatus(BranchStatusSection? section)
    {
        if (BranchStatus.HasBranch) BranchStatus.Show(section ?? BranchStatusSection.Branches);
        else Status = HasWorkspace ? "This workspace is not in a Git repository" : "Open a solution or project first";
    }

    private IEnumerable<PaletteEntry> BranchStatusCommands()
    {
        if (!BranchStatus.HasBranch) yield break;
        yield return Command("Git", "Switch or create a branch…", ShowBranchStatusCommand, BranchStatusSection.Branches, shortcut: "Ctrl+Alt+B", icon: "Git", detail: "On " + BranchStatus.Branch);
        yield return Command("Git", "Stash or bring back changes…", ShowBranchStatusCommand, BranchStatusSection.Stashes, icon: "Stack", detail: "Put uncommitted changes aside, and apply or pop them later");
        yield return Command("Git", "Open or add a worktree…", ShowBranchStatusCommand, BranchStatusSection.Worktrees, icon: "FolderOpen", detail: "Another folder with another branch of this repository checked out");
    }

    IUiDispatcher IBranchStatusHost.Dispatcher => _dispatcher;
    CancellationToken IBranchStatusHost.Lifetime => _lifetime.Token;
    void IBranchStatusHost.ReportBackgroundFault(Exception fault) => ReportBackgroundFault(fault);

    async Task IBranchStatusHost.LoadGitAsync()
    {
        if (!_gitToolOpened)
        {
            _gitToolOpened = true;
            await Features.Git.SetWorkspaceAsync(Workspace?.Path);
        }
        else await ExecuteWhenAvailableAsync(Features.Git.RefreshCommand);
    }

    Task IBranchStatusHost.ShowGitTabAsync(int tab) => GuardAsync(async () =>
    {
        await OpenGitCommand.ExecuteAsync(null);
        Features.Git.SelectedTab = tab;
    });
}
