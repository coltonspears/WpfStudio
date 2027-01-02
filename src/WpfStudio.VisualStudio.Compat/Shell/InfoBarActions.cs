using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The links and buttons of a message bar.
/// </summary>
internal sealed class InfoBarActions(IReadOnlyList<IVsInfoBarActionItem> items) : IVsInfoBarActionItemCollection
{
    public int Count => items.Count;

    public IVsInfoBarActionItem GetItem(int index)
    {
        return items[index];
    }
}
