using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Features.WpfExplorer;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.ViewModels;

/// <summary>The Cleanup tab of WPF Explorer as the shell serves it: WPF > Find unused XAML… and the tab's host.</summary>
public sealed partial class ShellViewModel : IXamlCleanupHost
{
    private WorkspaceStateStore<string>? _cleanupIgnored;
    private Action? _cleanupSourcesChanged;

    /// <summary>Connects the Cleanup tab; called once from the constructor.</summary>
    private void InitializeXamlCleanup()
    {
        WpfExplorer.Cleanup.Attach(this);
        WpfExplorer.Cleanup.Repeated.Attach(this);
        Messenger.Register<ShellViewModel, WorkspaceChangedMessage>(this, static (shell, message) => shell.WpfExplorer.Cleanup.SetWorkspace(message.Workspace));
        // Both follow every change to XAML or C# text: the index is rebuilt after one, and project analysis runs again.
        WpfExplorer.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(WpfExplorerViewModel.Summary)) _cleanupSourcesChanged?.Invoke();
        };
        XamlAnalysis.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(XamlAnalysis.IsRunning)) _cleanupSourcesChanged?.Invoke();
        };
    }

    /// <summary>WPF > Find unused XAML…: brings the Cleanup tab forward and analyzes the solution.</summary>
    [RelayCommand]
    private void FindUnusedXaml()
    {
        if (Workspace is null)
        {
            Status = "Open a solution to find unused XAML";
            return;
        }
        ShowToolCommand.Execute(Workbenches.WpfTools);
        WpfExplorer.Cleanup.IsSelected = true;
        if (!WpfExplorer.Cleanup.IsRunning) WpfExplorer.Cleanup.AnalyzeCommand.Execute(null);
    }

    WorkspaceSnapshot? IXamlCleanupHost.Workspace => Workspace;
    CancellationToken IXamlCleanupHost.Lifetime => _lifetime.Token;
    long IXamlCleanupHost.SourceRevision => XamlAnalysis.IndexRevision;

    event Action? IXamlCleanupHost.SourcesChanged
    {
        add => _cleanupSourcesChanged += value;
        remove => _cleanupSourcesChanged -= value;
    }

    Task IXamlCleanupHost.GuardAsync(Func<Task> action) => GuardAsync(action);
    void IXamlCleanupHost.ReportStatus(string status) => Status = status;

    IReadOnlyList<XamlDocumentOverlay> IXamlCleanupHost.OpenXamlOverlays() => [.. _store.Documents
        .Where(document => document.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
        .Select(document => new XamlDocumentOverlay(document.Path, document.Content, document.Version))];

    Task<XamlCleanupResult> IXamlCleanupHost.AnalyzeXamlCleanupAsync(XamlCleanupRequest request, CancellationToken token) => _workspace.AnalyzeXamlCleanupAsync(request, token);
    Task IXamlCleanupHost.NavigateAsync(string path, int line, int column) => NavigateAsync(path, line, column);
    async Task<string> IXamlCleanupHost.ReadCurrentTextAsync(string path, CancellationToken token) => (_store.Find(path) ?? await _store.OpenAsync(path, token)).Content;
    Task IXamlCleanupHost.ReleasingOpenedFilesAsync(IReadOnlyList<string> paths, Func<Task> body) => _verifiedEdits.ReleasingOpenedTargetsAsync(paths, body);

    async Task<bool> IXamlCleanupHost.ReviewAndApplyAsync(string title, IReadOnlyList<FileChange> changes, string warnings)
    {
        if (!await PreviewAsync(title, changes, warnings)) return false;
        await ApplyChangesAsync(changes);
        return true;
    }

    bool IXamlCleanupHost.CopyText(string text) => _clipboard.TrySetText(text);
    Task<string?> IXamlCleanupHost.PickExportPathAsync(string suggestedFileName) => _files.SaveFileAsync("Export the XAML cleanup report", "JSON (*.json)|*.json", suggestedFileName);
    Task<IReadOnlyList<string>> IXamlCleanupHost.LoadIgnoredAsync(string workspacePath, CancellationToken token) => CleanupIgnored.LoadAsync(workspacePath, token);
    Task IXamlCleanupHost.SaveIgnoredAsync(string workspacePath, IReadOnlyList<string> keys, CancellationToken token) => CleanupIgnored.SaveAsync(workspacePath, keys, token);
    /// <summary>Ignored findings, kept per workspace in the profile like the Task List's own items, never in the repository.</summary>
    private WorkspaceStateStore<string> CleanupIgnored => _cleanupIgnored ??= new("xaml-cleanup-ignored", _paths.DataDirectory);
}
