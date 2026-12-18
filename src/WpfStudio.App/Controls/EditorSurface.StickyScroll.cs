using WpfStudio.App.Controls.Editor;

namespace WpfStudio.App.Controls;

/// <summary>Sticky scroll: the headers of the scopes the view is inside, pinned over the top of the text once they scroll away.</summary>
public sealed partial class EditorSurface
{
    private StickyScrollStrip? _stickyScroll;

    internal StickyScrollStrip? StickyScroll => _stickyScroll;

    // Called last in the constructor. The strip attaches itself when the editor loads and costs nothing until it is scrolled.
    private void InitializeStickyScroll() => _stickyScroll = new StickyScrollStrip(this);
}
