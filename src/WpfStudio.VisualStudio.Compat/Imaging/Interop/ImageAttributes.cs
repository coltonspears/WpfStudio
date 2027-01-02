namespace Microsoft.VisualStudio.Imaging.Interop;

/// <summary>
/// How a picture from the image catalogue is wanted.
/// </summary>
public struct ImageAttributes
{
    public int StructSize;
    public uint Flags;
    public uint ImageType;
    public uint Format;
    public int LogicalWidth;
    public int LogicalHeight;
    public int Dpi;
    public uint Background;
}
