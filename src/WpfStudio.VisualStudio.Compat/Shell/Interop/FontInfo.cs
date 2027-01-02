namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A font the user chose.
/// </summary>
public struct FontInfo
{
    public int bFaceNameValid;
    public string bstrFaceName;
    public int bPointSizeValid;
    public ushort wPointSize;
    public int bCharSetValid;
    public byte iCharSet;
}
