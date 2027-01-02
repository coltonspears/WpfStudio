namespace Microsoft.VisualStudio.RpcContracts.Documents;

/// <summary>
/// The file that has another name.
/// </summary>
public class RenamedDocumentEventArgs : DocumentEventArgs
{
    public RenamedDocumentEventArgs(Uri moniker, Uri oldMoniker)
        : base(moniker)
    {
        OldMoniker = oldMoniker;
    }

    public Uri OldMoniker { get; }
}
