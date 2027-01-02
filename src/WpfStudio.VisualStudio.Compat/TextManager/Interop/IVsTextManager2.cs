using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.TextManager.Interop;

/// <summary>
/// Knows the editors.
/// </summary>
[ComImport]
[Guid("072A28FD-1AF3-48AF-9C85-C79404DBA30C")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IVsTextManager2
{
    [PreserveSig]
    int GetActiveView2(int fMustHaveFocus, IVsTextBuffer pBuffer, uint grfIncludeViewFrameType, out IVsTextView ppView);

    [PreserveSig]
    int NavigateToLineAndColumn2(IVsTextBuffer pBuffer, ref Guid guidDocViewType, int iStartRow, int iStartIndex, int iEndRow, int iEndIndex, uint grfIncludeViewFrameType);

    [PreserveSig]
    int NavigateToPosition2(IVsTextBuffer pBuffer, ref Guid guidDocViewType, int iPos, int iLen, uint grfIncludeViewFrameType);
}
