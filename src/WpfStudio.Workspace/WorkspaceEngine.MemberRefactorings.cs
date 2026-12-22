using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    /// <summary>A guard on the probe's budget; the light bulb asks for far less, as it probes at every pause of the caret.</summary>
    private const int MaximumQuickActionProbeMilliseconds = 10_000;

    public async Task<MemberRefactoringsResult> GetMemberRefactoringsAsync(MemberRefactoringsRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var document = GetDocument(request.Path, request.Version);
        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        ValidatePosition(request.Position, text.Length);
        var offers = await CSharpMemberRefactorings.GetOffersAsync(document, request.Position, cancellationToken).ConfigureAwait(false);
        if (request.QuickActionProbeMilliseconds <= 0 || offers.Count > 0) return new(request.Version, offers, HasQuickActions: offers.Count > 0 && request.QuickActionProbeMilliseconds > 0);
        // The light bulb's question: would Ctrl+. offer anything here? The same providers answer it, with a short budget and
        // without registering the actions, so a Ctrl+. list open meanwhile stays valid.
        var budget = TimeSpan.FromMilliseconds(Math.Min(request.QuickActionProbeMilliseconds, MaximumQuickActionProbeMilliseconds));
        var candidates = await CodeActionCatalog.GetAsync(document, new TextSpan(request.Position, 0), cancellationToken, budget).ConfigureAwait(false);
        return new(request.Version, offers, candidates.Count > 0, candidates.Any(candidate => candidate.Kind == "Fix"));
    }

    public async Task<WorkspaceEditResult> ApplyMemberRefactoringAsync(ApplyMemberRefactoringRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var document = GetDocument(request.Path, request.Version);
        var original = document.Project.Solution;
        var edit = await AheadOfChecksAsync(() => CSharpMemberRefactorings.ApplyAsync(document, request, cancellationToken)).ConfigureAwait(false);
        lock (_gate)
            if (!ReferenceEquals(original, CurrentSolution)) throw new InvalidOperationException("The workspace changed while the refactoring was computed. Try again.");
        var apiChanges = new List<ApiChange>();
        // The same path as a Ctrl+. action, so the review sees the same shape of edit.
        var action = CodeAction.Create(edit.Title, (CancellationToken _) => Task.FromResult(edit.Solution), equivalenceKey: null);
        var changes = await CodeActionCatalog.GetChangesAsync(action, original, cancellationToken, apiChanges).ConfigureAwait(false)
            ?? throw new InvalidOperationException("This refactoring would delete a file, which WpfStudio does not support yet.");
        var documents = new List<DocumentEdits>();
        var warnings = new List<string>(edit.Warnings);
        Dictionary<string, long> versions;
        lock (_gate) versions = _documents.Versions();
        foreach (var change in changes)
        {
            if (IsGenerated(change.Path))
            {
                warnings.Add($"Skipped generated file {Path.GetFileName(change.Path)}.");
                continue;
            }
            documents.Add(change.Before is null
                ? new DocumentEdits(change.Path, 0, change.Changes.Select(ToEdit).ToArray(), null, Create: true)
                : new DocumentEdits(change.Path, versions.GetValueOrDefault(Path.GetFullPath(change.Path)), change.Changes.Select(ToEdit).ToArray(), TextHash(change.Before.ToString())));
        }
        if (documents.Count == 0) throw new InvalidOperationException("This refactoring does not change any source file.");
        return new(documents, warnings, ApiChanges: apiChanges);
    }
}
