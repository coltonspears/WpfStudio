namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about a message bar.
/// </summary>
public interface IVsInfoBarUIEvents
{
    void OnClosed(IVsInfoBarUIElement infoBarUIElement);

    void OnActionItemClicked(IVsInfoBarUIElement infoBarUIElement, IVsInfoBarActionItem actionItem);
}
