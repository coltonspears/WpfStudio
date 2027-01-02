using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.TextManager.Interop;

/// <summary>
/// Values that are kept with something under ids.
/// </summary>
[ComImport]
[Guid("978A8E17-4DF8-432A-9623-D530A26452BC")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IVsUserData
{
    [PreserveSig]
    int GetData(ref Guid riidKey, out object pvtData);

    [PreserveSig]
    int SetData(ref Guid riidKey, object vtData);
}
