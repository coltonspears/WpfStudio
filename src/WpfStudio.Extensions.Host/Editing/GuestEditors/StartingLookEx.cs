using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using static Microsoft.VisualStudio.TextManager.Interop.TextViewInitFlags;

namespace WpfStudio.Extensions.Host.Editing.GuestEditors;

/// <summary>
/// Translates the older way in which an extension says how a new editor is set up.
/// </summary>
internal static class StartingLookEx
{
    /// <summary>
    /// Sets the options that stand for it.
    /// </summary>
    /// <param name="options">The editor's options.</param>
    /// <param name="flags">What counts in the look, and the scroll bars.</param>
    /// <param name="look">The look.</param>
    public static void SetUp(this IEditorOptions options, TextViewInitFlags flags, INITVIEW look)
    {
        options.SetOptionValue(DefaultTextViewHostOptions.HorizontalScrollBarId, flags.HasFlag(VIF_HSCROLL));
        options.SetOptionValue(DefaultTextViewHostOptions.VerticalScrollBarId, flags.HasFlag(VIF_VSCROLL));
        options.SetIf(flags, VIF_SET_WIDGET_MARGIN, DefaultTextViewHostOptions.GlyphMarginId, look.fWidgetMargin);
        options.SetIf(flags, VIF_SET_SELECTION_MARGIN, DefaultTextViewHostOptions.SelectionMarginId, look.fSelectionMargin);
        options.SetIf(flags, VIF_SET_VIRTUAL_SPACE, DefaultTextViewOptions.UseVirtualSpaceId, look.fVirtualSpace);
        options.SetIf(flags, VIF_SET_VISIBLE_WHITESPACE, DefaultTextViewOptions.UseVisibleWhitespaceId, look.fVisibleWhitespace);
        options.SetIf(flags, VIF_SET_OVERTYPE, DefaultTextViewOptions.OverwriteModeId, look.fOvertype);
        options.SetIf(flags, VIF_SET_DRAGDROPMOVE, DefaultTextViewOptions.DragDropEditingId, look.fDragDropMove);
        options.SetIf(flags, VIF_SET_HOTURLS, DefaultTextViewOptions.DisplayUrlsAsHyperlinksId, look.fHotURLs);
    }

    private static void SetIf(this IEditorOptions options, TextViewInitFlags flags, TextViewInitFlags wanted, EditorOptionKey<bool> option, uint value)
    {
        if (flags.HasFlag(wanted))
        {
            options.SetOptionValue(option, value != 0);
        }
    }
}
