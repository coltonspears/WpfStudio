using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Something to click in a message bar.
/// </summary>
public abstract class InfoBarActionItem : InfoBarTextSpan, IVsInfoBarActionItem
{
    protected InfoBarActionItem(string text, object actionContext = null)
        : base(text)
    {
        ActionContext = actionContext;
    }

    public object ActionContext { get; }

    public abstract bool IsButton { get; }
}
