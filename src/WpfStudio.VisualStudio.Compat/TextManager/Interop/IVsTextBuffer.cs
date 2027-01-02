using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.TextManager.Interop;

/// <summary>
/// A text.
/// </summary>
[ComImport]
[Guid("C08E5275-0D26-4DE9-8892-994024C23750")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IVsTextBuffer
{
    [PreserveSig]
    int GetLanguageServiceID(out Guid pguidLangService);

    [PreserveSig]
    int GetLastLineIndex(out int piLine, out int piIndex);

    [PreserveSig]
    int GetLengthOfLine(int iLine, out int piLength);

    [PreserveSig]
    int GetLineCount(out int piLineCount);

    [PreserveSig]
    int GetLineIndexOfPosition(int iPosition, out int piLine, out int piColumn);

    [PreserveSig]
    int GetPositionOfLine(int iLine, out int piPosition);

    [PreserveSig]
    int GetPositionOfLineIndex(int iLine, int iIndex, out int piPosition);

    [PreserveSig]
    int GetSize(out int piLength);

    [PreserveSig]
    int GetStateFlags(out uint pdwReadOnlyFlags);

    [PreserveSig]
    int InitializeContent(string pszText, int iLength);

    [PreserveSig]
    int LockBuffer();

    [PreserveSig]
    int LockBufferEx(uint dwFlags);

    [PreserveSig]
    int Reload(int fUndoable);

    [PreserveSig]
    int SetLanguageServiceID(ref Guid guidLangService);

    [PreserveSig]
    int SetStateFlags(uint dwReadOnlyFlags);

    [PreserveSig]
    int UnlockBuffer();

    [PreserveSig]
    int UnlockBufferEx(uint dwFlags);
}
