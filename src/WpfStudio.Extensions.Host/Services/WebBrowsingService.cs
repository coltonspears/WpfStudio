using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Opens web pages in the user's browser.
/// </summary>
/// <param name="browser">Opens them.</param>
public sealed class WebBrowsingService(IIdeBrowser browser) : IVsWebBrowsingService
{
    /// <inheritdoc/>
    public int Navigate(string lpszURL, uint dwNaviageFlags, out IVsWindowFrame? ppFrame)
    {
        ppFrame = null;

        return browser.Open(lpszURL) ? VSConstants.S_OK : VSConstants.E_INVALIDARG;
    }
}
