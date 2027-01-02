using Microsoft.VisualStudio.OLE.Interop;

namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Sees commands before anyone else.
/// </summary>
public interface IVsRegisterPriorityCommandTarget
{
    int RegisterPriorityCommandTarget(uint dwReserved, IOleCommandTarget pCmdTrgt, out uint pdwCookie);

    int UnregisterPriorityCommandTarget(uint dwCookie);
}
