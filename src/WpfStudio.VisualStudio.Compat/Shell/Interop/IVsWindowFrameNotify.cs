namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about the window frame it is in.
/// </summary>
public interface IVsWindowFrameNotify
{
    int OnShow(int fShow);

    int OnMove();

    int OnSize();

    int OnDockableChange(int fDockable);
}
