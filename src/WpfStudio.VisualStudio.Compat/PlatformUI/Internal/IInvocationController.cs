namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// Opens items.
/// </summary>
public interface IInvocationController
{
    bool Invoke(IEnumerable<object> items, InputSource inputSource, bool preview);
}
