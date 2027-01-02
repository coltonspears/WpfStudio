using Microsoft.VisualStudio.OLE.Interop;
using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.TextManager.Interop;

/// <summary>
/// An editor.
/// </summary>
[ComImport]
[Guid("BB23A14B-7C61-469A-9890-A95648CED5E6")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IVsTextView
{
    [PreserveSig]
    int AddCommandFilter(IOleCommandTarget pNewCmdTarg, out IOleCommandTarget ppNextCmdTarg);

    [PreserveSig]
    int CenterColumns(int iLine, int iLeftCol, int iColCount);

    [PreserveSig]
    int CenterLines(int iTopLine, int iCount);

    [PreserveSig]
    int ClearSelection(int fMoveToAnchor);

    [PreserveSig]
    int CloseView();

    [PreserveSig]
    int EnsureSpanVisible(TextSpan span);

    [PreserveSig]
    int GetBuffer(out IVsTextLines ppBuffer);

    [PreserveSig]
    int GetCaretPos(out int piLine, out int piColumn);

    [PreserveSig]
    int GetLineAndColumn(int iPos, out int piLine, out int piIndex);

    [PreserveSig]
    int GetLineHeight(out int piLineHeight);

    [PreserveSig]
    int GetNearestPosition(int iLine, int iCol, out int piPos, out int piVirtualSpaces);

    [PreserveSig]
    int GetPointOfLineColumn(int iLine, int iCol, [In, Out, MarshalAs(UnmanagedType.LPArray)] POINT[] ppt);

    [PreserveSig]
    int GetScrollInfo(int iBar, out int piMinUnit, out int piMaxUnit, out int piVisibleUnits, out int piFirstVisibleUnit);

    [PreserveSig]
    int GetSelectedText(out string pbstrText);

    [PreserveSig]
    int GetSelection(out int piAnchorLine, out int piAnchorCol, out int piEndLine, out int piEndCol);

    [PreserveSig]
    TextSelMode GetSelectionMode();

    [PreserveSig]
    int GetSelectionSpan([In, Out, MarshalAs(UnmanagedType.LPArray)] TextSpan[] pSpan);

    [PreserveSig]
    int GetTextStream(int iTopLine, int iTopCol, int iBottomLine, int iBottomCol, out string pbstrText);

    [PreserveSig]
    IntPtr GetWindowHandle();

    [PreserveSig]
    int GetWordExtent(int iLine, int iCol, uint dwFlags, [In, Out, MarshalAs(UnmanagedType.LPArray)] TextSpan[] pSpan);

    [PreserveSig]
    int HighlightMatchingBrace(uint dwFlags, uint cSpans, [In, MarshalAs(UnmanagedType.LPArray)] TextSpan[] rgBaseSpans);

    [PreserveSig]
    int Initialize(IVsTextLines pBuffer, IntPtr hwndParent, uint InitFlags, [In, MarshalAs(UnmanagedType.LPArray)] INITVIEW[] pInitView);

    [PreserveSig]
    int PositionCaretForEditing(int iLine, int cIndentLevels);

    [PreserveSig]
    int RemoveCommandFilter(IOleCommandTarget pCmdTarg);

    [PreserveSig]
    int ReplaceTextOnLine(int iLine, int iStartCol, int iCharsToReplace, string pszNewText, int iNewLen);

    [PreserveSig]
    int SendExplicitFocus();

    [PreserveSig]
    int SetBuffer(IVsTextLines pBuffer);

    [PreserveSig]
    int SetCaretPos(int iLine, int iColumn);

    [PreserveSig]
    int SetScrollPosition(int iBar, int iFirstVisibleUnit);

    [PreserveSig]
    int SetSelection(int iAnchorLine, int iAnchorCol, int iEndLine, int iEndCol);

    [PreserveSig]
    int SetSelectionMode(TextSelMode iSelMode);

    [PreserveSig]
    int SetTopLine(int iBaseLine);

    [PreserveSig]
    int UpdateViewFrameCaption();
}
