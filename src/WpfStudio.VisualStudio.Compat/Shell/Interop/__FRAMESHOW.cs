namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// How a frame showed or hid.
/// </summary>
public enum __FRAMESHOW
{
    FRAMESHOW_Hidden = 0,
    FRAMESHOW_WinHidden = 0,
    FRAMESHOW_WinShown = 1,
    FRAMESHOW_TabActivated = 2,
    FRAMESHOW_TabDeactivated = 3,
    FRAMESHOW_WinRestored = 4,
    FRAMESHOW_WinMinimized = 5,
    FRAMESHOW_WinMaximized = 6,
    FRAMESHOW_WinClosed = 7,
    FRAMESHOW_DestroyMultInst = 8,
    FRAMESHOW_AutoHideSlideBegin = 9
}
