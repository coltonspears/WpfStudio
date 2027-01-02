using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// The place in the window where message bars show.
/// </summary>
public sealed class InfoBarHost : IVsInfoBarHost
{
    /// <inheritdoc/>
    public void AddInfoBar(IVsUIElement uiElement) => (uiElement as InfoBarElement)?.Show();

    /// <inheritdoc/>
    public void RemoveInfoBar(IVsUIElement uiElement) => (uiElement as InfoBarElement)?.Close();
}
