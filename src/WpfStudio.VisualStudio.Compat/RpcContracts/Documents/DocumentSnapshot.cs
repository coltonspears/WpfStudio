namespace Microsoft.VisualStudio.RpcContracts.Documents;

/// <summary>
/// An open file.
/// </summary>
public class DocumentSnapshot
{
    public DocumentSnapshot(Uri moniker)
    {
        Moniker = moniker;
    }

    public DocumentSnapshot(Uri moniker, bool isDirty, bool isReadOnly)
        : this(moniker, isDirty, isReadOnly, isInitialized: true)
    {
    }

    public DocumentSnapshot(Uri moniker, bool isDirty, bool isReadOnly, bool isInitialized)
        : this(moniker)
    {
        IsDirty = isDirty;
        IsReadOnly = isReadOnly;
        IsInitialized = isInitialized;
    }

    public Uri Moniker { get; }

    public bool IsDirty { get; }

    public bool IsReadOnly { get; }

    public bool IsInitialized { get; }
}
