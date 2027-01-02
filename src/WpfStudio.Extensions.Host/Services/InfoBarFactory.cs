using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Makes message bars.
/// </summary>
/// <param name="infoBars">WpfStudio's message bars.</param>
public sealed class InfoBarFactory(IIdeInfoBars infoBars) : IVsInfoBarUIFactory
{
    /// <inheritdoc/>
    public IVsInfoBarUIElement CreateInfoBar(IVsInfoBar infoBar) => new InfoBarElement(infoBars, infoBar);
}
