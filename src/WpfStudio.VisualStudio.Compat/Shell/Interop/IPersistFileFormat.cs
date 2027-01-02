using System.Runtime.InteropServices;
using Microsoft.VisualStudio.OLE.Interop;

namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Something that is kept in a file.
/// </summary>
[ComImport]
[Guid("3AFAE242-B530-11d0-8199-00A0C91BBEE3")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IPersistFileFormat : IPersist
{
    [PreserveSig]
    new int GetClassID(out Guid pClassID);

    [PreserveSig]
    int IsDirty(out int pfIsDirty);

    [PreserveSig]
    int InitNew(uint nFormatIndex);

    [PreserveSig]
    int Load(string pszFilename, uint grfMode, int fReadOnly);

    [PreserveSig]
    int Save(string pszFilename, int fRemember, uint nFormatIndex);

    [PreserveSig]
    int SaveCompleted(string pszFilename);

    [PreserveSig]
    int GetCurFile(out string ppszFilename, out uint pnFormatIndex);

    [PreserveSig]
    int GetFormatList(out string ppszFormatList);
}
