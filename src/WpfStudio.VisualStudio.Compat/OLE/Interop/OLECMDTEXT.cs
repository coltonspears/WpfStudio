using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.OLE.Interop;

/// <summary>
/// The text of a command.
/// </summary>
// The text itself begins at the last field, right behind the numbers.
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct OLECMDTEXT
{
    public uint cmdtextf;
    public uint cwActual;
    public uint cwBuf;
    public IntPtr rgwz;
}
