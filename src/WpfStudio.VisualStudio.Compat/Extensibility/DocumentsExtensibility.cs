using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.Extensibility.Hosting;
using Microsoft.VisualStudio.RpcContracts.Documents;
using Microsoft.VisualStudio.RpcContracts.OpenDocument;

namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// The open files.
/// </summary>
public class DocumentsExtensibility : ExtensibilityPoint
{
    private readonly IDocumentServices _documents;

    internal DocumentsExtensibility(IDocumentServices documents)
    {
        _documents = documents;
    }

    public Task<IReadOnlyList<DocumentSnapshot>> GetOpenDocumentsAsync(CancellationToken token) => _documents.GetOpenAsync(token);

    public async Task<DocumentSnapshot> GetOpenDocumentAsync(Uri moniker, CancellationToken token) =>
        (await _documents.GetOpenAsync(token)).FirstOrDefault(document => document.Moniker == moniker);

    public Task<DocumentSnapshot> OpenDocumentAsync(Uri moniker, CancellationToken token) => _documents.OpenAsync(moniker, token);

    public Task<DocumentSnapshot> OpenDocumentAsync(Uri moniker, OpenDocumentOptions options, CancellationToken token) => _documents.OpenAsync(moniker, token);

    public async Task<ITextDocumentSnapshot> OpenTextDocumentAsync(Uri filePath, CancellationToken cancellationToken)
    {
        await _documents.OpenAsync(filePath, cancellationToken);

        return await _documents.ReadTextAsync(filePath, cancellationToken);
    }

    public Task<ITextDocumentSnapshot> OpenTextDocumentAsync(Uri filePath, OpenDocumentOptions options, CancellationToken cancellationToken) => OpenTextDocumentAsync(filePath, cancellationToken);

    public Task<ITextDocumentSnapshot> GetTextDocumentSnapshotAsync(DocumentSnapshot documentSnapshot, CancellationToken cancellationToken) =>
        _documents.ReadTextAsync(documentSnapshot.Moniker, cancellationToken);

    public Task SaveDocumentAsync(Uri moniker, CancellationToken token) => _documents.SaveAsync(moniker, token);

    public Task SaveAllAsync(CancellationToken token) => _documents.SaveAllAsync(token);

    public Task CloseDocumentAsync(Uri moniker, SaveDocumentOption option, CancellationToken token) => _documents.CloseAsync(moniker, option, token);

    public Task<IDisposable> SubscribeAsync(IDocumentEventsListener listener, string filterRegex, CancellationToken token) => _documents.SubscribeAsync(listener, filterRegex, token);
}
