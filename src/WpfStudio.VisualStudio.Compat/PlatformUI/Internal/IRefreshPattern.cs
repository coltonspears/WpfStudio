namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// An item that can read again what is below it.
/// </summary>
public interface IRefreshPattern
{
    System.Threading.Tasks.Task RefreshAsync();

    void CancelLoad();
}
