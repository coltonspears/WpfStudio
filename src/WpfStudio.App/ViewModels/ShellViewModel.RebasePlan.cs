using System.ComponentModel;
using System.Runtime.ExceptionServices;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Git;
using WpfStudio.App.Features.RebasePlan;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Git.RebasePlan;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Tools > Rebase commits…: the interactive rebase form. It works on the repository of the open workspace, as the Git pane does,
/// and after Git changes the branch it refreshes the Git pane, the editors' change margins and the project.
/// </summary>
public sealed partial class ShellViewModel : IRebasePlanHost
{
    private RebasePlanViewModel? _rebasePlan;

    /// <summary>The form's model, made on first use; the overlay that shows it is built when it first opens.</summary>
    public RebasePlanViewModel RebasePlan => _rebasePlan ??= CreateRebasePlan();

    private RebasePlanViewModel CreateRebasePlan()
    {
        var form = new RebasePlanViewModel(new RebasePlanRunner(), this);
        form.PropertyChanged += OnRebasePlanChanged;
        return form;
    }

    private void OnRebasePlanChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(RebasePlanViewModel.IsOpen)) return;
        // The designer's native surface would draw over the overlay, as for the other overlays.
        if (RebasePlan.IsOpen) Designer.IsOverlayOpen = true;
        else UpdateDesignerOverlay();
    }

    [RelayCommand]
    private Task OpenRebasePlanAsync() => GuardAsync(() => RebasePlan.OpenAsync());

    string? IRebasePlanHost.RebasePlanWorkspacePath => Workspace?.Path;

    Task<bool> IRebasePlanHost.SaveBeforeRebaseAsync() => ((IWorkspaceMutationHost)this).SaveBeforeMutationAsync();

    /// <summary>
    /// A rebase rewrites the working tree and the branch, so it waits for the Git pane and the package manager, as they wait for
    /// each other. The other way round, a running rebase makes <see cref="IWorkspaceMutationHost.SaveBeforeMutationAsync"/> refuse,
    /// which every Git or package action that changes files asks first.
    /// </summary>
    string? IRebasePlanHost.RebaseBlockedReason =>
        Features.Git.IsBusy ? RebasePlanViewModel.GitBusyText : Features.Packages.IsBusy ? "Wait for the package operation to finish." : null;

    /// <summary>
    /// The pane runs nothing else while this holds its gate (and Packages refuse while it is busy). The pane's own token is not passed
    /// on: it is cancelled by the pane's Stop and by opening another workspace, and killing Git in the middle of a rebase is left to
    /// the form's Cancel. Opening another workspace waits for the command instead. The pane reports a failure in its log as for its own
    /// actions; the form gets the same exception back.
    /// </summary>
    async Task<bool> IRebasePlanHost.RunAsGitOperationAsync(string label, Func<CancellationToken, Task> action, CancellationToken cancel)
    {
        var ran = false;
        ExceptionDispatchInfo? failure = null;
        await ((IGitOperationHost)Features.Git).RunAsync(label, async _ =>
        {
            ran = true;
            try
            {
                await action(cancel);
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
                throw;
            }
        }, cancel);
        failure?.Throw();
        return ran;
    }

    void IRebasePlanHost.RebasePlanChangedRepository()
    {
        var git = Features.Git;
        if (git.HasRepository && git.RefreshCommand.CanExecute(null)) git.RefreshCommand.ExecuteAsync(null).Forget(ReportBackgroundFault);
        RefreshEditorGit();
        GuardAsync(WorkspaceMutatedAsync).Forget(ReportBackgroundFault);
    }

    void IRebasePlanHost.ShowRebaseConflicts() => GuardAsync(async () =>
    {
        await OpenGitCommand.ExecuteAsync(null);
        Features.Git.SelectedTab = GitViewModel.ChangesTab;
    }).Forget(ReportBackgroundFault);

    void IRebasePlanHost.ReportRebaseStatus(string text) => Status = text;
}
