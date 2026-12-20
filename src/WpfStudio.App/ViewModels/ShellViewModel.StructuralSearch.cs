using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.StructuralSearch;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Edit > Structural search and replace…: the overlay's host. The worker reads, matches and rewrites; the shell gives it the
/// editors' text first, opens matches, and applies a replacement through the change review like a rename.
/// </summary>
public sealed partial class ShellViewModel : IStructuralSearchHost
{
    private WorkspaceStateStore<StructuralSearchSavedSearch>? _structuralSearches;

    /// <summary>Built when first opened; it keeps its pattern and results while the shell lives.</summary>
    public StructuralSearchViewModel StructuralSearch => field ??= new(this);

    [RelayCommand]
    private Task OpenStructuralSearchAsync() => GuardAsync(() => StructuralSearch.OpenCommand.ExecuteAsync(null));

    WorkspaceSnapshot? IStructuralSearchHost.Workspace => Workspace;
    CancellationToken IStructuralSearchHost.Lifetime => _lifetime.Token;
    bool IStructuralSearchHost.IsLanguageServiceConnected => _workspace.IsConnected;
    string? IStructuralSearchHost.ActiveCSharpPath => ActiveDocument is { IsCSharp: true } editor ? editor.State.Path : null;

    string? IStructuralSearchHost.ActiveProjectPath
    {
        get
        {
            var project = ActiveDocument is { } editor
                ? Workspace?.Projects.FirstOrDefault(project => project.Files.Any(file => file.Path.Equals(editor.State.Path, StringComparison.OrdinalIgnoreCase)))
                : null;
            return (project ?? StartupProject)?.ProjectPath;
        }
    }

    Task<StructuralSearchResult> IStructuralSearchHost.FindStructuralAsync(StructuralSearchRequest request, CancellationToken token) => _workspace.FindStructuralAsync(request, token);
    Task<StructuralSearchReplaceResult> IStructuralSearchHost.ReplaceStructuralAsync(StructuralSearchReplaceRequest request, CancellationToken token) => _workspace.ReplaceStructuralAsync(request, token);

    async Task<string?> IStructuralSearchHost.SynchronizeAsync(CancellationToken token)
    {
        // As a rename does: the worker gets every open buffer, then reads the files that changed on disk.
        var synchronized = await _workspace.ReconcileNameProjectionsAsync(OpenLanguageBuffers(), token);
        if (!synchronized.Accepted) throw new InvalidOperationException(synchronized.Status ?? "Editor buffers could not be given to the language service. Try again.");
        var refresh = await _workspace.RefreshAllDiskDocumentsAsync(token);
        return refresh.Accepted && !refresh.Truncated && refresh.PendingFiles == 0 ? null
            : refresh.Status ?? "Some changed files could not be read yet, so they were searched as they were.";
    }

    async Task<bool> IStructuralSearchHost.ReviewAndApplyAsync(string title, WorkspaceEditResult edit)
    {
        bool applied = await ReviewAndApplyAsync(title, edit);
        if (applied) XamlAnalysis.RequestKeepingResults();
        return applied;
    }

    Task IStructuralSearchHost.NavigateAsync(string path, int line, int column)
    {
        RecordNavigationOrigin();
        return NavigateAsync(path, line, column);
    }

    Task<IReadOnlyList<StructuralSearchSavedSearch>> IStructuralSearchHost.LoadSearchesAsync(string workspacePath, CancellationToken token) =>
        StructuralSearches.LoadAsync(workspacePath, token);

    Task IStructuralSearchHost.SaveSearchesAsync(string workspacePath, IReadOnlyList<StructuralSearchSavedSearch> searches, CancellationToken token) =>
        StructuralSearches.SaveAsync(workspacePath, searches, token);

    void IStructuralSearchHost.ShowStatus(string status) => Status = status;

    void IStructuralSearchHost.StructuralSearchOverlayChanged()
    {
        UpdateDesignerOverlay();
        if (StructuralSearch.IsOpen) Designer.IsOverlayOpen = true;
    }

    /// <summary>The last search and the named ones, kept per workspace in the profile like search history, never in the repository.</summary>
    private WorkspaceStateStore<StructuralSearchSavedSearch> StructuralSearches => _structuralSearches ??= new("structural-searches", _paths.DataDirectory);
}
