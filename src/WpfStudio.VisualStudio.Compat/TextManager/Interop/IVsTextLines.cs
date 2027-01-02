using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.TextManager.Interop;

/// <summary>
/// A text that is read and changed by its lines.
/// </summary>
[ComImport]
[Guid("ECF3E19D-149C-43AA-80C2-D0A46946DAA3")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IVsTextLines : IVsTextBuffer
{
    [PreserveSig]
    new int GetLanguageServiceID(out Guid pguidLangService);

    [PreserveSig]
    new int GetLastLineIndex(out int piLine, out int piIndex);

    [PreserveSig]
    new int GetLengthOfLine(int iLine, out int piLength);

    [PreserveSig]
    new int GetLineCount(out int piLineCount);

    [PreserveSig]
    new int GetLineIndexOfPosition(int iPosition, out int piLine, out int piColumn);

    [PreserveSig]
    new int GetPositionOfLine(int iLine, out int piPosition);

    [PreserveSig]
    new int GetPositionOfLineIndex(int iLine, int iIndex, out int piPosition);

    [PreserveSig]
    new int GetSize(out int piLength);

    [PreserveSig]
    new int GetStateFlags(out uint pdwReadOnlyFlags);

    [PreserveSig]
    new int InitializeContent(string pszText, int iLength);

    [PreserveSig]
    new int LockBuffer();

    [PreserveSig]
    new int LockBufferEx(uint dwFlags);

    [PreserveSig]
    new int Reload(int fUndoable);

    [PreserveSig]
    new int SetLanguageServiceID(ref Guid guidLangService);

    [PreserveSig]
    new int SetStateFlags(uint dwReadOnlyFlags);

    [PreserveSig]
    new int UnlockBuffer();

    [PreserveSig]
    new int UnlockBufferEx(uint dwFlags);

    [PreserveSig]
    int CanReplaceLines(int iStartLine, int iStartIndex, int iEndLine, int iEndIndex, int iNewLen);

    [PreserveSig]
    int CreateEditPoint(int iLine, int iIndex, [MarshalAs(UnmanagedType.IDispatch)] out object ppEditPoint);

    [PreserveSig]
    int GetLineText(int iStartLine, int iStartIndex, int iEndLine, int iEndIndex, out string pbstrBuf);

    [PreserveSig]
    int GetPairExtents([In, MarshalAs(UnmanagedType.LPArray)] TextSpan[] pSpanIn, [In, Out, MarshalAs(UnmanagedType.LPArray)] TextSpan[] pSpanOut);

    [PreserveSig]
    int ReloadLines(int iStartLine, int iStartIndex, int iEndLine, int iEndIndex, IntPtr pszText, int iNewLen, [In, Out, MarshalAs(UnmanagedType.LPArray)] TextSpan[] pChangedSpan);

    [PreserveSig]
    int ReplaceLines(int iStartLine, int iStartIndex, int iEndLine, int iEndIndex, IntPtr pszText, int iNewLen, [In, Out, MarshalAs(UnmanagedType.LPArray)] TextSpan[] pChangedSpan);

    [PreserveSig]
    int ReplaceLinesEx(uint dwFlags, int iStartLine, int iStartIndex, int iEndLine, int iEndIndex, IntPtr pszText, int iNewLen, [In, Out, MarshalAs(UnmanagedType.LPArray)] TextSpan[] pChangedSpan);

    [PreserveSig]
    int UnadviseTextLinesEvents(uint dwCookie);
}
