using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.UnusedCode;
using WpfStudio.Contracts;
using WpfStudio.Core;

namespace WpfStudio.App.ViewModels;

/// <summary>Code > Find unused code… as the shell serves it: the overlay, built the first time it opens, and its host.</summary>
public sealed partial class ShellViewModel : IUnusedCodeHost
{
    private WorkspaceStateStore<string>? _unusedCodeIgnored;

    /// <summary>The Find unused code overlay; null until it is first opened.</summary>
    public UnusedCodeViewModel? UnusedCode { get; private set; }

    [RelayCommand]
    private void FindUnusedCode()
    {
        if (Workspace is null)
        {
            Status = "Open a solution to find unused code";
            return;
        }
        if (UnusedCode is null)
        {
            UnusedCode = new(this);
            OnPropertyChanged(nameof(UnusedCode));
            // The designer's native preview draws above WPF content. Another overlay closing over this one, such as the change review
            // Remove… opens, must not bring it back while this one stays open.
            Designer.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(Designer.IsOverlayOpen) && UnusedCode?.IsOpen == true && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
            };
        }
        UnusedCode.Open();
    }

    WorkspaceSnapshot? IUnusedCodeHost.Workspace => Workspace;
    string? IUnusedCodeHost.ActivePath => ActiveDocument?.State.Path;

    IReadOnlyList<XamlDocumentOverlay> IUnusedCodeHost.OpenXamlOverlays() => [.. _store.Documents
        .Where(document => document.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
        .Select(document => new XamlDocumentOverlay(document.Path, document.Content, document.Version))];

    Task<UnusedCodeReport> IUnusedCodeHost.FindUnusedCodeAsync(UnusedCodeRequest request, CancellationToken token) => _workspace.FindUnusedCodeAsync(request, token);
    Task<WorkspaceEditResult> IUnusedCodeHost.RemoveUnusedCodeAsync(UnusedCodeRemovalRequest request, CancellationToken token) => _workspace.RemoveUnusedCodeAsync(request, token);
    Task<bool> IUnusedCodeHost.ReviewAndApplyAsync(string title, WorkspaceEditResult result) => ReviewAndApplyAsync(title, result);
    Task IUnusedCodeHost.NavigateAsync(string path, int line, int column) => NavigateAsync(path, line, column);
    bool IUnusedCodeHost.CopyText(string text) => _clipboard.TrySetText(text);
    Task<IReadOnlyList<string>> IUnusedCodeHost.LoadIgnoredAsync(string workspacePath, CancellationToken token) => UnusedCodeIgnored.LoadAsync(workspacePath, token);
    Task IUnusedCodeHost.SaveIgnoredAsync(string workspacePath, IReadOnlyList<string> keys, CancellationToken token) => UnusedCodeIgnored.SaveAsync(workspacePath, keys, token);
    void IUnusedCodeHost.ShowStatus(string status) => Status = status;

    void IUnusedCodeHost.UnusedCodeOverlayChanged()
    {
        UpdateDesignerOverlay();
        if (UnusedCode?.IsOpen == true) Designer.IsOverlayOpen = true;
    }

    /// <summary>Ignored declarations, kept per workspace in the profile, never in the repository.</summary>
    private WorkspaceStateStore<string> UnusedCodeIgnored => _unusedCodeIgnored ??= new("unused-code-ignored", _paths.DataDirectory);
}
