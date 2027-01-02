namespace Microsoft.VisualStudio.TextManager.Interop;

/// <summary>
/// Which fields of <see cref="INITVIEW"/> count for a new editor, and whether it has scroll bars.
/// </summary>
[Flags]
public enum TextViewInitFlags
{
    VIF_DEFAULT = 0,
    VIF_SET_WIDGET_MARGIN = 1,
    VIF_SET_SELECTION_MARGIN = 2,
    VIF_SET_VIRTUAL_SPACE = 4,
    VIF_SET_INDENT_MODE = 8,
    VIF_SET_STREAM_SEL_MODE = 16,
    VIF_SET_VISIBLE_WHITESPACE = 32,
    VIF_SET_OVERTYPE = 64,
    VIF_SET_DRAGDROPMOVE = 128,
    VIF_SET_HOTURLS = 256,
    VIF_HSCROLL = 1048576,
    VIF_VSCROLL = 2097152,
    VIF_UPDATE_STATUS_BAR = 4194304,
}
