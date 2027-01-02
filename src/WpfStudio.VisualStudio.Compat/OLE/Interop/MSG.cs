namespace Microsoft.VisualStudio.OLE.Interop;

/// <summary>
/// A Windows message.
/// </summary>
public struct MSG
{
    public IntPtr hwnd;
    public uint message;
    public IntPtr wParam;
    public IntPtr lParam;
    public uint time;
    public POINT pt;
}
