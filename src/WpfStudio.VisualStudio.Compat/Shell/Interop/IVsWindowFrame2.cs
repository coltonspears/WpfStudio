namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// More of a window frame: news about it.
/// </summary>
public interface IVsWindowFrame2
{
    int Advise(IVsWindowFrameNotify pNotify, out uint pdwCookie);

    int Unadvise(uint dwCookie);

    int ActivateOwnerDockedWindow();
}
