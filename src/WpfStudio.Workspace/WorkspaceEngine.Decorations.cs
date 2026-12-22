using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    public async Task<EditorDecorationsResult> GetEditorDecorationsAsync(DocumentRequest request, CancellationToken cancellationToken)
    {
        var document = await GetDocumentAsync(request.Path, request.Version, cancellationToken).ConfigureAwait(false);
        var spans = await EditorDecorations.ClassifyAsync(document, cancellationToken).ConfigureAwait(false);
        var hints = await EditorDecorations.GetHintsAsync(document, cancellationToken).ConfigureAwait(false);
        lock (_gate)
            return _documents.Version(Path.GetFullPath(request.Path)) == request.Version && IsCurrent(document)
                ? new(request.Version, spans, hints) : new(request.Version, [], []);
    }
}
