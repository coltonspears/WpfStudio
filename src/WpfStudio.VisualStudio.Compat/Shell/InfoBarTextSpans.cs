using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The texts of a message bar.
/// </summary>
internal sealed class InfoBarTextSpans(IReadOnlyList<IVsInfoBarTextSpan> items) : IVsInfoBarTextSpanCollection
{
    public int Count => items.Count;

    public IVsInfoBarTextSpan GetSpan(int index)
    {
        return items[index];
    }
}
