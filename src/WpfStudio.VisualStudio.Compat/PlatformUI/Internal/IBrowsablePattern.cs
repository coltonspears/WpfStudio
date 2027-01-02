namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// An item whose properties can be shown.
/// </summary>
public interface IBrowsablePattern
{
    object GetBrowseObject();
}
