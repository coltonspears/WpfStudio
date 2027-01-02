using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.OLE.Interop;

/// <summary>
/// Something that knows its class.
/// </summary>
[ComImport]
[Guid("0000010c-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IPersist
{
    [PreserveSig]
    int GetClassID(out Guid pClassID);
}
