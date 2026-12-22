using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Dependencies;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.ViewModels;

/// <summary>Tools > Project dependencies: what each project references, why, and what appears unused.</summary>
public sealed partial class ShellViewModel : IProjectDependenciesHost
{
    public ProjectDependenciesViewModel ProjectDependencies => field ??= new(this);

    /// <summary>Opens the overlay; reading the restore files and asking the language service start from there, not before.</summary>
    [RelayCommand]
    private void OpenProjectDependencies()
    {
        if (Workspace is null)
        {
            Status = "Open a solution to see its project dependencies";
            return;
        }
        ProjectDependencies.OpenCommand.Execute(null);
    }

    WorkspaceSnapshot? IProjectDependenciesHost.Workspace => Workspace;
    CancellationToken IProjectDependenciesHost.Lifetime => _lifetime.Token;
    void IProjectDependenciesHost.ShowStatus(string status) => Status = status;

    IReadOnlyList<XamlDocumentOverlay> IProjectDependenciesHost.OpenXamlOverlays() => [.. _store.Documents
        .Where(document => document.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
        .Select(document => new XamlDocumentOverlay(document.Path, document.Content, document.Version))];

    Task<ProjectDependencyUseResult> IProjectDependenciesHost.GetProjectDependencyUseAsync(ProjectDependencyUseRequest request, CancellationToken cancellationToken)
        => _workspace.GetProjectDependencyUseAsync(request with { Configuration = Configuration }, cancellationToken);

    Task<string> IProjectDependenciesHost.ReadProjectFileAsync(string projectPath) => ((ISolutionExplorerFileHost)this).ReadProjectFileAsync(projectPath);

    Task<bool> IProjectDependenciesHost.ReviewAndApplyAsync(string title, IReadOnlyList<FileChange> changes, string notes)
        => ((ISolutionExplorerFileHost)this).ReviewAndApplyAsync(title, changes, notes, save: true);

    Task IProjectDependenciesHost.RestoreProjectAsync(string projectPath)
        => ((ISolutionExplorerFileHost)this).RunDotNetAsync("Restore", ["restore", projectPath], Path.GetDirectoryName(projectPath) ?? Environment.CurrentDirectory);

    void IProjectDependenciesHost.ProjectFilesChanged(string status) => ((ISolutionExplorerFileHost)this).ProjectFilesChanged(status);

    void IProjectDependenciesHost.DependenciesOverlayChanged()
    {
        UpdateDesignerOverlay();
        if (ProjectDependencies.IsOpen) Designer.IsOverlayOpen = true;
    }
}
