namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A font as Windows describes it.
/// </summary>
public struct LOGFONTW
{
    public int lfHeight;
    public int lfWeight;
    public byte lfItalic;
    public ushort[] lfFaceName;
}
