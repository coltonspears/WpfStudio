namespace Microsoft.VisualStudio.TextManager.Interop;

/// <summary>
/// A part of a text by lines and places in them.
/// </summary>
public struct TextSpan
{
    public int iStartLine;
    public int iStartIndex;
    public int iEndLine;
    public int iEndIndex;
}
