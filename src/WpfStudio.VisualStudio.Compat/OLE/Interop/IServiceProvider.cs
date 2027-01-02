using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.OLE.Interop;

/// <summary>
/// Hands out services by their id.
/// </summary>
[ComImport]
[Guid("6d5140c1-7436-11ce-8034-00aa006009fa")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IServiceProvider
{
    [PreserveSig]
    int QueryService(ref Guid guidService, ref Guid riid, out IntPtr ppvObject);
}
