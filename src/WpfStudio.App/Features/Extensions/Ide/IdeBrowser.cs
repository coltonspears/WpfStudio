using WpfStudio.Contracts;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// Opens web pages for extensions.
/// </summary>
/// <param name="desktop">Hands addresses to the desktop.</param>
public sealed class IdeBrowser(IDesktopService desktop) : IIdeBrowser
{
    /// <inheritdoc/>
    public bool Open(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        desktop.OpenUrl(uri.AbsoluteUri);

        return true;
    }
}
