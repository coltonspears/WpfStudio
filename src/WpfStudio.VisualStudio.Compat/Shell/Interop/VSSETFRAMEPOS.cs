namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Where a frame goes.
/// </summary>
public enum VSSETFRAMEPOS
{
    SFP_fMove = -2147483648,
    SFP_fDock = 1,
    SFP_fTab = 2,
    SFP_fFloat = 3,
    SFP_fMdiChild = 4,
    SFP_maskFrameMode = 15,
    SFP_fDockTop = 16,
    SFP_fTabFirst = 16,
    SFP_fDockBottom = 32,
    SFP_fTabLast = 32,
    SFP_fDockLeft = 48,
    SFP_fTabPrevious = 48,
    SFP_fDockRight = 64,
    SFP_fTabNext = 64,
    SFP_maskPosition = 240,
    SFP_fSize = 1073741824
}
