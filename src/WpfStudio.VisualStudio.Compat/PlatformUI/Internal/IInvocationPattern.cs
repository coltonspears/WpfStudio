namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// An item that can be opened.
/// </summary>
public interface IInvocationPattern
{
    bool CanPreview { get; }

    IInvocationController InvocationController { get; }
}
