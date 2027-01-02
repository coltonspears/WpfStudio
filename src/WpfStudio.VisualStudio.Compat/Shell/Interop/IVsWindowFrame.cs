namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The frame around a tool window or document.
/// </summary>
public interface IVsWindowFrame
{
    int Show();

    int Hide();

    int IsVisible();

    int ShowNoActivate();

    int CloseFrame(uint grfSaveOptions);

    int SetFramePos(VSSETFRAMEPOS dwSFP, ref Guid rguidRelativeTo, int x, int y, int cx, int cy);

    int GetFramePos(VSSETFRAMEPOS[] pdwSFP, out Guid pguidRelativeTo, out int px, out int py, out int pcx, out int pcy);

    int GetProperty(int propid, out object pvar);

    int SetProperty(int propid, object var);

    int GetGuidProperty(int propid, out Guid pguid);

    int SetGuidProperty(int propid, ref Guid rguid);

    int QueryViewInterface(ref Guid riid, out IntPtr ppv);

    int IsOnScreen(out int pfOnScreen);
}
