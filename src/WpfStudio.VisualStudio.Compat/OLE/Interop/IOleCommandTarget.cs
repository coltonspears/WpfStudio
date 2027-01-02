using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.OLE.Interop;

/// <summary>
/// Answers whether commands are available, and runs them.
/// </summary>
[ComImport]
[Guid("b722bccb-4e68-101b-a2bc-00aa00404770")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IOleCommandTarget
{
    [PreserveSig]
    int QueryStatus(ref Guid pguidCmdGroup, uint cCmds, [In, Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] OLECMD[] prgCmds, IntPtr pCmdText);

    [PreserveSig]
    int Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut);
}
