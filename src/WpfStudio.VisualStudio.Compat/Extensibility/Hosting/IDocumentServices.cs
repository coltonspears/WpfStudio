using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.RpcContracts.Documents;

namespace Microsoft.VisualStudio.Extensibility.Hosting;

/// <summary>
/// The open files.
/// </summary>
internal interface IDocumentServices
{
    Task<IReadOnlyList<DocumentSnapshot>> GetOpenAsync(CancellationToken cancellationToken);

    Task<DocumentSnapshot> OpenAsync(Uri file, CancellationToken cancellationToken);

    Task SaveAsync(Uri file, CancellationToken cancellationToken);

    Task SaveAllAsync(CancellationToken cancellationToken);

    Task CloseAsync(Uri file, SaveDocumentOption option, CancellationToken cancellationToken);

    Task<ITextDocumentSnapshot> ReadTextAsync(Uri file, CancellationToken cancellationToken);

    Task<IDisposable> SubscribeAsync(IDocumentEventsListener listener, string filter, CancellationToken cancellationToken);
}
