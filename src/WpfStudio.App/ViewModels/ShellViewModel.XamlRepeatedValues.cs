using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Features.WpfExplorer;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The Repeated values section of WPF Explorer's Cleanup tab as the shell serves it: WPF > Find repeated XAML values…, the
/// section's host, and "Use resource … everywhere" from the editor's XAML refactorings.
/// </summary>
public sealed partial class ShellViewModel : IXamlRepeatedValuesHost
{
    private const string RepeatedValuesStale = "XAML changed while the change was prepared. Search again.";

    /// <summary>WPF > Find repeated XAML values…: brings the Cleanup tab forward, opens the section and searches the solution.</summary>
    [RelayCommand]
    private void FindRepeatedXamlValues()
    {
        if (Workspace is null)
        {
            Status = "Open a solution to find repeated XAML values";
            return;
        }
        var repeated = ShowRepeatedValues();
        if (!repeated.IsRunning) repeated.FindCommand.Execute(null);
    }

    private XamlRepeatedValuesViewModel ShowRepeatedValues()
    {
        ShowToolCommand.Execute(Workbenches.WpfTools);
        WpfExplorer.Cleanup.IsSelected = true;
        WpfExplorer.Cleanup.Repeated.IsExpanded = true;
        return WpfExplorer.Cleanup.Repeated;
    }

    /// <summary>The editor's "Use resource 'Key' everywhere (n)": a fresh search of that value, then the review of every place that can use it.</summary>
    private Task UseXamlResourceEverywhereAsync((string Kind, string Value, string Key) everywhere)
    {
        if (Workspace is null)
        {
            Status = "Open a solution to use a resource everywhere";
            return Task.CompletedTask;
        }
        return ShowRepeatedValues().UseResourceEverywhereAsync(everywhere.Kind, everywhere.Value, everywhere.Key);
    }

    WorkspaceSnapshot? IXamlRepeatedValuesHost.Workspace => Workspace;
    CancellationToken IXamlRepeatedValuesHost.Lifetime => _lifetime.Token;
    long IXamlRepeatedValuesHost.SourceRevision => XamlAnalysis.IndexRevision;

    // The Cleanup tab's own signal: both follow every change to XAML or C# text.
    event Action? IXamlRepeatedValuesHost.SourcesChanged
    {
        add => _cleanupSourcesChanged += value;
        remove => _cleanupSourcesChanged -= value;
    }

    Task IXamlRepeatedValuesHost.GuardAsync(Func<Task> action) => GuardAsync(action);
    void IXamlRepeatedValuesHost.ReportStatus(string status) => Status = status;
    IReadOnlyList<XamlDocumentOverlay> IXamlRepeatedValuesHost.OpenXamlOverlays() => ((IXamlCleanupHost)this).OpenXamlOverlays();

    Task<XamlRepeatedValuesResult> IXamlRepeatedValuesHost.FindXamlRepeatedValuesAsync(XamlRepeatedValuesRequest request, CancellationToken token) =>
        _workspace.FindXamlRepeatedValuesAsync(request, token);

    Task<XamlRefactoringResult> IXamlRepeatedValuesHost.EditXamlRepeatedValuesAsync(XamlRepeatedValueEditRequest request, CancellationToken token) =>
        _workspace.EditXamlRepeatedValuesAsync(request, token);

    Task IXamlRepeatedValuesHost.NavigateAsync(string path, int line, int column) => NavigateAsync(path, line, column);

    /// <summary>
    /// The worker's edit goes through the same review as a XAML refactoring: every target must have the snapshot it was computed
    /// for, be editable, and still be that buffer when the review is accepted. Files it opened to check close again unless kept.
    /// </summary>
    async Task<bool> IXamlRepeatedValuesHost.ReviewAsync(string title, WorkspaceEditResult edit)
    {
        VerifiedEditPipeline.RequireVerifiedTargets(edit.Documents, "The change", "Search again.");
        foreach (var target in edit.Documents) EnsureCodeActionTargetEditable(target.Path);
        var applied = false;
        await _verifiedEdits.ReleasingOpenedTargetsAsync(edit.Documents.Select(target => target.Path), async () =>
        {
            var changes = await _edits.PrepareAsync(edit, _lifetime.Token);
            var targets = edit.Documents.Select(target => _store.Find(target.Path)).OfType<DocumentState>().Select(_verifiedEdits.Remember).ToArray();
            bool Current() => !_disposed && targets.All(unchanged => unchanged());
            switch (await _verifiedEdits.ReviewAsync(title, changes, string.Join(Environment.NewLine, edit.Warnings), Current))
            {
                case VerifiedEditReview.Unchanged:
                    Status = "This would change nothing.";
                    return;
                case VerifiedEditReview.Declined:
                    Status = title + ": cancelled";
                    return;
                case VerifiedEditReview.StaleBeforeReview or VerifiedEditReview.StaleAfterReview:
                    throw new InvalidOperationException(RepeatedValuesStale);
            }
            await _verifiedEdits.ApplyAsync(changes, Current, _lifetime.Token);
            applied = true;
        });
        return applied;
    }
}
