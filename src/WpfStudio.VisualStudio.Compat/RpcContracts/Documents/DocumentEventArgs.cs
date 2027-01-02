namespace Microsoft.VisualStudio.RpcContracts.Documents;

/// <summary>
/// The file to which something happened.
/// </summary>
public class DocumentEventArgs : EventArgs
{
    public DocumentEventArgs(Uri moniker)
    {
        Moniker = moniker;
    }

    public Uri Moniker { get; }
}
