namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Makes message bars.
/// </summary>
public interface IVsInfoBarUIFactory
{
    IVsInfoBarUIElement CreateInfoBar(IVsInfoBar infoBar);
}
