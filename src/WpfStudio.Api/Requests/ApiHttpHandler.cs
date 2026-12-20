using System.Net;
using System.Net.Security;
using WpfStudio.Core.Net;

namespace WpfStudio.Api.Requests;

/// <summary>Builds <see cref="SocketsHttpHandler"/> instances with shared proxy, cookie, timeout, and certificate rules.</summary>
internal static class ApiHttpHandler
{
    public const int DefaultMaxAutomaticRedirections = 10;
    public static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DefaultPooledConnectionLifetime = TimeSpan.FromMinutes(5);

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5359",
        Justification = "Only for a request whose sender turned certificate verification off, which is on by default, to reach a development server with a self-signed certificate.")]
    public static SocketsHttpHandler Create(
        ProxyConfiguration proxy,
        bool verifyCertificates,
        bool useCookies,
        CookieContainer? cookies = null,
        bool? allowAutoRedirect = null,
        int? maxAutomaticRedirections = null,
        DecompressionMethods? automaticDecompression = null,
        TimeSpan? connectTimeout = null,
        TimeSpan? pooledConnectionLifetime = null)
    {
        var attachCookies = useCookies && cookies is not null;
        var handler = new SocketsHttpHandler
        {
            Proxy = proxy.CreateProxy(),
            UseProxy = true,
            UseCookies = attachCookies,
            ConnectTimeout = connectTimeout ?? DefaultConnectTimeout,
        };
        if (allowAutoRedirect is { } redirect)
        {
            handler.AllowAutoRedirect = redirect;
        }
        if (maxAutomaticRedirections is { } maxRedirects)
        {
            handler.MaxAutomaticRedirections = maxRedirects;
        }
        if (automaticDecompression is { } decompression)
        {
            handler.AutomaticDecompression = decompression;
        }
        if (pooledConnectionLifetime is { } lifetime)
        {
            handler.PooledConnectionLifetime = lifetime;
        }
        if (attachCookies)
        {
            handler.CookieContainer = cookies!;
        }
        if (!verifyCertificates)
        {
            handler.SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = static (_, _, _, _) => true,
            };
        }
        return handler;
    }
}
