namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The content of a message bar.
/// </summary>
public interface IVsInfoBar
{
    Imaging.Interop.ImageMoniker Image { get; }

    bool IsCloseButtonVisible { get; }

    IVsInfoBarTextSpanCollection TextSpans { get; }

    IVsInfoBarActionItemCollection ActionItems { get; }
}
