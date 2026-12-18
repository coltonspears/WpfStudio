using System.Windows;
using System.Windows.Controls;

namespace WpfStudio.App.Features.Git;

/// <summary>
/// The Worktrees section. It reads Git only while it is on screen: Loaded starts a read and Unloaded (another tab, the pane closing)
/// cancels it. The shell's part (opening a workspace, the clipboard, the folder picker) comes from the view model of the window it is in.
/// </summary>
public partial class GitWorktreesView : UserControl
{
    public GitWorktreesView() => InitializeComponent();

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (DataContext is not GitWorktreesViewModel model) return;
        // The shell is the view model of the window the pane is in. A pane floated into a window of its own finds none, and the
        // actions that need the shell say so.
        if (Window.GetWindow(this)?.DataContext is IGitWorktreeShell shell) model.Shell = shell;
        model.Activate();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args) => (DataContext as GitWorktreesViewModel)?.Deactivate();
}
