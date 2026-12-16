using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>Requests that only need a file's syntax. They parse the text they are given, so they answer while projects load and for files outside them.</summary>
public sealed partial class WorkspaceEngine
{
    public async Task<IReadOnlyList<SourceRange>> GetSelectionRangesAsync(SyntaxRequest request, CancellationToken cancellationToken)
    {
        ValidatePosition(request.Start, request.Text.Length);
        var tree = ParseForSyntax(request, cancellationToken);
        var root = await tree.GetRootAsync(cancellationToken).ConfigureAwait(false);
        return SyntaxOutline.Around(root, new(request.Start, Math.Clamp(request.Length, 0, request.Text.Length - request.Start)))
            .Select(span => new SourceRange(span.Start, span.Length)).ToArray();
    }

    public async Task<IReadOnlyList<OutlineEntry>> GetOutlineAsync(SyntaxRequest request, CancellationToken cancellationToken)
    {
        var tree = ParseForSyntax(request, cancellationToken);
        return SyntaxOutline.Declarations(await tree.GetRootAsync(cancellationToken).ConfigureAwait(false), cancellationToken);
    }

    // The project's options decide which #if branches are code, and which language version reads it.
    private Microsoft.CodeAnalysis.SyntaxTree ParseForSyntax(SyntaxRequest request, CancellationToken cancellationToken)
    {
        CSharpParseOptions? options;
        lock (_gate)
            options = CurrentSolution is { } solution && solution.GetDocumentIdsWithFilePath(Path.GetFullPath(request.Path)).FirstOrDefault() is { } id
                ? solution.GetProject(id.ProjectId)?.ParseOptions as CSharpParseOptions : null;
        return CSharpSyntaxTree.ParseText(request.Text, options ?? new CSharpParseOptions(LanguageVersion.Preview), request.Path, cancellationToken: cancellationToken);
    }
}
