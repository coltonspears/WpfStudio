using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.UserSecrets;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects.UserSecrets;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The user secrets overlay: opened from the Build menu and the command palette for the current project, hosted over the
/// window like project properties. The shell answers the overlay's questions (projects, the change review, unsaved editors)
/// and refreshes open editors and the project model after the overlay wrote a file. It never sees a secret value.
/// </summary>
public sealed partial class ShellViewModel : IUserSecretsHost
{
    private UserSecretsViewModel? _userSecrets;

    /// <summary>Created when the window first binds to it; it reads nothing until opened.</summary>
    public UserSecretsViewModel UserSecrets => _userSecrets ??= CreateUserSecrets();

    /// <summary>Where secrets.json files are looked for; tests point it at a temporary folder before the overlay is first used.</summary>
    internal UserSecretsLocation? UserSecretsRoot { get; set; }

    private UserSecretsViewModel CreateUserSecrets()
    {
        var secrets = new UserSecretsViewModel(this, _clipboard, () => new UserSecretsStore(UserSecretsRoot ??= UserSecretsLocation.ForThisMachine()));
        // The designer's native preview would cover the overlay; while it is open the flag stays on whatever the others decide.
        secrets.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(UserSecretsViewModel.IsOpen)) return;
            if (secrets.IsOpen) Designer.IsOverlayOpen = true; else UpdateDesignerOverlay();
        };
        Designer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Designer.IsOverlayOpen) && secrets.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
        };
        // Another workspace, or none, makes the projects shown stale.
        var shownWorkspace = Workspace?.Path;
        Messenger.Register<UserSecretsViewModel, WorkspaceChangedMessage>(secrets, (recipient, message) =>
        {
            if (message.Workspace?.Path is { } path && string.Equals(path, shownWorkspace, StringComparison.OrdinalIgnoreCase)) return;
            shownWorkspace = message.Workspace?.Path;
            if (recipient.IsOpen) recipient.WorkspaceClosed();
        });
        return secrets;
    }

    /// <summary>The secrets of the project Build project builds (the active file's), else the startup project.</summary>
    [RelayCommand]
    private Task ManageUserSecretsAsync() => GuardAsync(() => UserSecrets.OpenAsync(CurrentProject?.ProjectPath ?? StartupProject?.ProjectPath));

    IReadOnlyList<WorkspaceProject> IUserSecretsHost.WorkspaceProjects => [.. Projects];
    Task<bool> IUserSecretsHost.ReviewChangesAsync(string title, IReadOnlyList<FileChange> changes, string warnings) => PreviewAsync(title, changes, warnings);
    bool IUserSecretsHost.HasUnsavedEdits(string path) => _store.Find(path) is { IsDirty: true };

    async Task IUserSecretsHost.FilesWrittenAsync(string? projectPath, IReadOnlyList<string> paths)
    {
        // An editor that shows one of the files, without edits of its own, shows what is on disk now.
        foreach (var path in paths)
            if (_store.Find(path) is { IsDirty: false } document)
            {
                await _store.ReloadAsync(document, _lifetime.Token);
                if (Documents.FirstOrDefault(editor => ReferenceEquals(editor.State, document)) is { } editor) ExternalChanges.Forget(editor);
            }
        if (projectPath is not null) RefreshProjectModelAsync("The project file changed. Refreshing the project model…").Forget(ReportBackgroundFault);
    }
}
