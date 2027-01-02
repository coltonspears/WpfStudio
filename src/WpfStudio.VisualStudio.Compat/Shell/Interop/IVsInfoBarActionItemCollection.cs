namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The links and buttons of a message bar.
/// </summary>
public interface IVsInfoBarActionItemCollection
{
    int Count { get; }

    IVsInfoBarActionItem GetItem(int index);
}
