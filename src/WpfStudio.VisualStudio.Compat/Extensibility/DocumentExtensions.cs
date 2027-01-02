using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.RpcContracts.Documents;

namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// What can be done with an open file.
/// </summary>
public static class DocumentExtensions
{
    public static Task<ITextDocumentSnapshot> AsTextDocumentAsync(this DocumentSnapshot snapshot, VisualStudioExtensibility extensibility, CancellationToken cancellationToken) =>
        extensibility.Services.Documents.ReadTextAsync(snapshot.Moniker, cancellationToken);

    public static Task SaveAsync(this DocumentSnapshot snapshot, VisualStudioExtensibility extensibility, CancellationToken cancellationToken) =>
        extensibility.Services.Documents.SaveAsync(snapshot.Moniker, cancellationToken);

    public static Task CloseAsync(this DocumentSnapshot snapshot, SaveDocumentOption option, VisualStudioExtensibility extensibility, CancellationToken cancellationToken) =>
        extensibility.Services.Documents.CloseAsync(snapshot.Moniker, option, cancellationToken);
}
