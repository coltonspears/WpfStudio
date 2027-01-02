namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The texts of a message bar.
/// </summary>
public interface IVsInfoBarTextSpanCollection
{
    int Count { get; }

    IVsInfoBarTextSpan GetSpan(int index);
}
