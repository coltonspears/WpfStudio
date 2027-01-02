using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.TextManager.Interop;

/// <summary>
/// Knows the editors.
/// </summary>
[ComImport]
[Guid("909F83E3-B3FC-4BBF-8820-64378744B39B")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IVsTextManager
{
    [PreserveSig]
    int GetActiveView(int fMustHaveFocus, IVsTextBuffer pBuffer, out IVsTextView ppView);

    [PreserveSig]
    int NavigateToLineAndColumn(IVsTextBuffer pBuffer, ref Guid guidDocViewType, int iStartRow, int iStartIndex, int iEndRow, int iEndIndex);

    [PreserveSig]
    int NavigateToPosition(IVsTextBuffer pBuffer, ref Guid guidDocViewType, int iPos, int iLen);
}
