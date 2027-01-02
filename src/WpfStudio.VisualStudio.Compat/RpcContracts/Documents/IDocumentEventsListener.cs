using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.RpcContracts.Documents;

/// <summary>
/// Hears what happens to open files.
/// </summary>
public interface IDocumentEventsListener : IDisposable
{
    Task OpenedAsync(DocumentEventArgs e, CancellationToken token);

    Task ClosedAsync(DocumentEventArgs e, CancellationToken token);

    Task SavingAsync(DocumentEventArgs e, CancellationToken token);

    Task SavedAsync(DocumentEventArgs e, CancellationToken token);

    [Support(ApiSupport.Partial, "A file with a new name is told as closed and opened.")]
    Task RenamedAsync(RenamedDocumentEventArgs e, CancellationToken token);

    Task ShownAsync(DocumentEventArgs e, CancellationToken token);

    Task HiddenAsync(DocumentEventArgs e, CancellationToken token);
}
