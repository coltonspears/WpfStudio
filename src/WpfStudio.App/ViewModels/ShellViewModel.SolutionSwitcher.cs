using WpfStudio.App.Features.Git;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>The solution switcher: the list behind the solution's name in the status bar, and its palette entry.</summary>
public sealed partial class ShellViewModel : ISolutionSwitcherHost
{
    /// <summary>Recent solutions and the others in this repository, to move to with a click or two keys.</summary>
    public SolutionSwitcherViewModel Solutions => field ??= new(this);

    private IEnumerable<PaletteEntry> SolutionSwitcherCommands()
    {
        yield return Command("File", "Switch solution…", Solutions.ShowCommand, shortcut: "Ctrl+Alt+O", icon: "Swap", detail: "Recent solutions and the others in this repository");
    }

    string? ISolutionSwitcherHost.WorkspacePath => Workspace?.Path;
    CancellationToken ISolutionSwitcherHost.Lifetime => _lifetime.Token;
    Task ISolutionSwitcherHost.OpenWorkspaceHereAsync(string path) => GuardAsync(() => OpenAndLoadBehindAsync(path));
    void ISolutionSwitcherHost.OpenWorkspaceInNewWindow(string path) => ((IGitWorktreeShell)this).OpenWorktreeInNewWindow(path);
    void ISolutionSwitcherHost.RecentWorkspacesEdited() => SaveSettingsAsync().Forget(ReportBackgroundFault);
    void ISolutionSwitcherHost.ReportStatus(string status) => Status = status;
    void ISolutionSwitcherHost.ReportBackgroundFault(Exception fault) => ReportBackgroundFault(fault);
}
