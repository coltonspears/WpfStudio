using System.ComponentModel;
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
