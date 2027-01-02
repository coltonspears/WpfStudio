namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The attributes of a file to be changed.
/// </summary>
public struct VSQEQS_FILE_ATTRIBUTE_DATA
{
    public uint dwFileAttributes;
    public uint nFileSizeHigh;
    public uint nFileSizeLow;
}
