using WpfStudio.App.Controls.Editor;

namespace WpfStudio.App.Controls;

/// <summary>The values of the stopped frame after the lines that use them, while debugging (Controls/Editor/DebugInlineView.cs).</summary>
public sealed partial class EditorSurface
{
    /// <summary>Set once, when the view is installed.</summary>
    internal DebugInlineView? InlineValues { get; set; }

    /// <summary>
    /// How much room the values take after a 1-based line's text, padding included; 0 when the line shows none. The blame note
    /// after the caret's line starts past them, so the two never overlap.
    /// </summary>
    internal double DebugInlineWidth(int line) => InlineValues?.WidthAt(line) ?? 0;
}
