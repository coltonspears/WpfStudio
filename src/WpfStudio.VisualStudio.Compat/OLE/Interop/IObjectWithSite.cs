using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.OLE.Interop;

/// <summary>
/// Takes a site, the object through which its services are reached.
/// </summary>
[ComImport]
[Guid("fc4801a3-2ba9-11cf-a229-00aa003d7352")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IObjectWithSite
{
    void SetSite([MarshalAs(UnmanagedType.IUnknown)] object pUnkSite);

    void GetSite(ref Guid riid, out IntPtr ppvSite);
}
