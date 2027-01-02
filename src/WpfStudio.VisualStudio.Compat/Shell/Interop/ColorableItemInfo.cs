namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A colour the user chose.
/// </summary>
public struct ColorableItemInfo
{
    public int bForegroundValid;
    public uint crForeground;
    public int bBackgroundValid;
    public uint crBackground;
    public int bFontFlagsValid;
    public uint dwFontFlags;
}
