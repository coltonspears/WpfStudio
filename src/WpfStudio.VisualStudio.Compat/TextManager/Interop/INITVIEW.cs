using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.TextManager.Interop;

/// <summary>
/// How a new editor is set up. Each field counts only where its flag in <see cref="TextViewInitFlags"/> is set.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct INITVIEW
{
    public uint fVirtualSpace;

    public uint fStreamSelMode;

    public vsIndentStyle IndentStyle;

    public uint fWidgetMargin;

    public uint fSelectionMargin;

    public uint fVisibleWhitespace;

    public uint fOvertype;

    public uint fDragDropMove;

    public uint fHotURLs;
}
