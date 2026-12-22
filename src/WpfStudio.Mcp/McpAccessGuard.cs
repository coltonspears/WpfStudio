using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace WpfStudio.Mcp;

/// <summary>
/// Decides whether a request may reach the server at all. Three checks, each against a different way in:
/// the connection must come from this machine; the Host and Origin headers must name it, which stops a web page
/// from reaching the server through a DNS name that resolves to 127.0.0.1; and the request must carry the token,
/// which stops every other program of every other user on the machine.
/// </summary>
internal sealed class McpAccessGuard(StudioMcpOptions options)
{
    private readonly byte[] _token = Encoding.UTF8.GetBytes(options.Token);

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (context.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote))
        {
            await Refuse(context, StatusCodes.Status403Forbidden, "This server accepts connections from this machine only.");
            return;
        }
        if (!IsLocalHost(context.Request.Host))
        {
            await Refuse(context, StatusCodes.Status403Forbidden, "The Host header does not name this machine.");
            return;
        }
        // A browser sends Origin with every cross-site request; a local client either sends none or names this machine.
        if (context.Request.Headers.Origin is { Count: > 0 } origin && !origin.All(IsLocalOrigin))
        {
            await Refuse(context, StatusCodes.Status403Forbidden, "Requests from web pages are not accepted.");
            return;
        }
        if (!HasToken(context.Request))
        {
            context.Response.Headers.WWWAuthenticate = "Bearer realm=\"WpfStudio\"";
            await Refuse(context, StatusCodes.Status401Unauthorized, "Send the token from WpfStudio's settings as 'Authorization: Bearer <token>'.");
            return;
        }
        await next(context);
    }

    private bool HasToken(HttpRequest request)
    {
        string header = request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return false;
        // The comparison takes the same time wherever the first wrong byte is, so timing tells a guesser nothing.
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(header[7..].Trim()), _token);
    }

    private static bool IsLocalHost(HostString host) => host.HasValue && IsLocalName(host.Host);

    private static bool IsLocalOrigin(string? origin) => Uri.TryCreate(origin, UriKind.Absolute, out var uri) && IsLocalName(uri.Host);

    private static bool IsLocalName(string name) =>
        name.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(name.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address));

    private static Task Refuse(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(message, context.RequestAborted);
    }
}
