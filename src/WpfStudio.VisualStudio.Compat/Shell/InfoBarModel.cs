using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The text, links and buttons of a message bar.
/// </summary>
public class InfoBarModel : IVsInfoBar
{
    private readonly InfoBarTextSpans _spans;
    private readonly InfoBarActions _actions;

    public InfoBarModel(string text, Imaging.Interop.ImageMoniker image = default, bool isCloseButtonVisible = true)
        : this([new InfoBarTextSpan(text)], [], image, isCloseButtonVisible)
    {
    }

    public InfoBarModel(string text, IEnumerable<IVsInfoBarActionItem> actionItems, Imaging.Interop.ImageMoniker image = default, bool isCloseButtonVisible = true)
        : this([new InfoBarTextSpan(text)], actionItems, image, isCloseButtonVisible)
    {
    }

    public InfoBarModel(IEnumerable<IVsInfoBarTextSpan> textSpans, Imaging.Interop.ImageMoniker image = default, bool isCloseButtonVisible = true)
        : this(textSpans, [], image, isCloseButtonVisible)
    {
    }

    public InfoBarModel(IEnumerable<IVsInfoBarTextSpan> textSpans, IEnumerable<IVsInfoBarActionItem> actionItems, Imaging.Interop.ImageMoniker image = default, bool isCloseButtonVisible = true)
    {
        _spans = new InfoBarTextSpans([.. textSpans]);
        _actions = new InfoBarActions([.. actionItems]);
        Image = image;
        IsCloseButtonVisible = isCloseButtonVisible;
    }

    public Imaging.Interop.ImageMoniker Image { get; }

    public bool IsCloseButtonVisible { get; }

    public IVsInfoBarTextSpanCollection TextSpans => _spans;

    public IVsInfoBarActionItemCollection ActionItems => _actions;
}
