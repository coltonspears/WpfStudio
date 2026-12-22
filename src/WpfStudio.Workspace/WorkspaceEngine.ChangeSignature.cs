using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// Change signature and the member refactorings that go with it (expression or block body, introduce parameter, invert if).
/// Each computes edits for the change review and applies nothing itself.
/// </summary>
public sealed partial class WorkspaceEngine
{
    public async Task<ChangeSignatureInfo> GetChangeSignatureAsync(ChangeSignatureRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var document = GetDocument(request.Path, request.Version);
        return await ChangeSignature.DescribeAsync(document, request.Position, request.Version, cancellationToken).ConfigureAwait(false);
    }

    public async Task<WorkspaceEditResult> ChangeSignatureAsync(ChangeSignatureApplyRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var document = GetDocument(request.Path, request.Version);
        var outcome = await ChangeSignature.ApplyAsync(document, request.Position, request.Parameters, cancellationToken).ConfigureAwait(false);
        return await SolutionEditAsync(document.Project.Solution, outcome, cancellationToken).ConfigureAwait(false);
    }

    public async Task<WorkspaceEditResult> RefactorMemberAsync(BodyRefactoringRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var document = GetDocument(request.Path, request.Version);
        var outcome = await CSharpBodyRefactorings.ApplyAsync(document, request.Kind, request.Start, request.Length, request.Name, cancellationToken).ConfigureAwait(false);
        return await SolutionEditAsync(document.Project.Solution, outcome, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The changed documents of <paramref name="outcome"/> as edits the client verifies against the text they were computed from.</summary>
    private async Task<WorkspaceEditResult> SolutionEditAsync(Solution original, SignatureChangeOutcome outcome, CancellationToken cancellationToken)
    {
        Dictionary<string, long> versions;
        lock (_gate)
        {
            if (_pages.Pending || !ReferenceEquals(original, CurrentSolution))
                throw new InvalidOperationException("The workspace changed while the refactoring was computed. Try again.");
            versions = _documents.Versions();
        }
        var edits = new Dictionary<string, DocumentEdits>(StringComparer.OrdinalIgnoreCase);
        var warnings = outcome.Warnings.ToList();
        foreach (var project in outcome.Solution.GetChanges(original).GetProjectChanges())
            foreach (var id in project.GetChangedDocuments())
            {
                var before = original.GetDocument(id)!;
                if (before.FilePath is not { } path) continue;
                if (IsGenerated(path))
                {
                    warnings.Add($"Skipped generated file {Path.GetFileName(path)}.");
                    continue;
                }
                var changes = await outcome.Solution.GetDocument(id)!.GetTextChangesAsync(before, cancellationToken).ConfigureAwait(false);
                var text = (await before.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString();
                var edit = new DocumentEdits(path, versions.GetValueOrDefault(Path.GetFullPath(path)), changes.Select(ToEdit).ToArray(), TextHash(text));
                // A file linked into several projects is one file: its contexts must agree, which the refactoring has checked.
                edits.TryAdd(path, edit);
            }
        if (edits.Count == 0) throw new InvalidOperationException("This refactoring would change nothing here.");
        var apiChanges = await PublicSurface.ChangedAsync(original, outcome.Solution, cancellationToken).ConfigureAwait(false);
        return new([.. edits.Values], warnings, ApiChanges: apiChanges);
    }
}
