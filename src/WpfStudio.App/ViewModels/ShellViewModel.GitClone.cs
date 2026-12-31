using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Git;
using WpfStudio.App.Features.GitClone;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

public sealed partial class ShellViewModel : IGitCloneHost
{
    /// <summary>File > Clone repository. Created when the window first binds to it.</summary>
    public GitCloneViewModel GitClone => field ??= CreateGitClone();

    /// <summary>The folder of the last clone, from the settings until the form is first used.</summary>
    private string _cloneFolder = "";

    private GitCloneViewModel CreateGitClone()
    {
        var service = new GitService();
        var clone = new GitCloneViewModel(this, service.CloneAsync, SynchronizationContext.Current) { ParentFolder = _cloneFolder };
        clone.PropertyChanged += (_, args) =>
        {
            // The designer's native preview would cover the overlay.
            if (args.PropertyName != nameof(GitCloneViewModel.IsOpen)) return;
            if (clone.IsOpen) Designer.IsOverlayOpen = true;
            else UpdateDesignerOverlay();
        };
        return clone;
    }

    [RelayCommand]
    private Task CloneRepositoryAsync() => GuardAsync(GitClone.OpenAsync);

    string? IGitCloneHost.LastWorkspace => Workspace?.Path ?? RecentWorkspaces.FirstOrDefault();
    string? IGitCloneHost.ClipboardText => _clipboard.TryGetText();
    Task<string?> IGitCloneHost.PickFolderAsync(string title, string? start) => _files.OpenFolderAsync(title, start);
    Task IGitCloneHost.OpenClonedAsync(string path) => GuardAsync(() => OpenAndLoadBehindAsync(path));
    void IGitCloneHost.ShowFolder(string path) => _desktop.Reveal(path);

    void IGitCloneHost.SaveCloneFolder()
    {
        _cloneFolder = GitClone.ParentFolder;
        SaveSettingsAsync().Forget(ReportBackgroundFault);
    }
}
