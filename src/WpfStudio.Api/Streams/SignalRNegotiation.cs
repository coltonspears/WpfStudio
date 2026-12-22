using System.Text;
using System.Text.Json;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Streams;

/// <summary>
/// A hub's answer to <c>POST {hub}/negotiate</c>: the connection to open and the transports it offers, a redirect to
/// another endpoint (as Azure SignalR Service sends), or an error.
/// </summary>
public sealed record SignalRNegotiation
{
    public int Version { get; init; }
    public string? ConnectionId { get; init; }
    public string? ConnectionToken { get; init; }
    /// <summary>The transports the hub offers, by name: WebSockets, ServerSentEvents, LongPolling.</summary>
    public IReadOnlyList<string> Transports { get; init; } = [];
    public string? RedirectUrl { get; init; }
    public string? AccessToken { get; init; }
    public string? Error { get; init; }

    public bool IsRedirect => RedirectUrl is { Length: > 0 };
    public bool OffersWebSockets => Transports.Contains("WebSockets", StringComparer.OrdinalIgnoreCase);
    /// <summary>What goes in the WebSocket address as <c>id</c>: the token from version 1 on, the connection id before.</summary>
    public string? Id => Version >= 1 ? ConnectionToken ?? ConnectionId : ConnectionId;

    /// <summary>Reads the negotiate response. Throws <see cref="ApiRequestException"/> when it is not one.</summary>
    public static SignalRNegotiation Parse(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new ApiRequestException("The hub's negotiate response is not a JSON object.");
            var transports = new List<string>();
            if (root.TryGetProperty("availableTransports", out var available) && available.ValueKind == JsonValueKind.Array)
                foreach (var transport in available.EnumerateArray())
                    if (transport.ValueKind == JsonValueKind.Object && Text(transport, "transport") is { Length: > 0 } name) transports.Add(name);
            return new SignalRNegotiation
            {
                Version = root.TryGetProperty("negotiateVersion", out var version) && version.TryGetInt32(out var number) ? number : 0,
                ConnectionId = Text(root, "connectionId"),
                ConnectionToken = Text(root, "connectionToken"),
                Transports = transports,
                RedirectUrl = Text(root, "url"),
                AccessToken = Text(root, "accessToken"),
                Error = Text(root, "error"),
            };
        }
        catch (JsonException exception)
        {
            throw new ApiRequestException("The hub's negotiate response is not JSON: " + exception.Message, exception);
        }
        catch (InvalidOperationException exception)
        {
            throw new ApiRequestException("The hub's negotiate response could not be read: " + exception.Message, exception);
        }
    }

    /// <summary>The transports offered, in words, for a sentence: "Server-Sent Events and Long Polling".</summary>
    public string DescribeTransports()
    {
        var names = Transports.Select(Describe).ToList();
        return names.Count switch { 0 => "no transport", 1 => names[0], _ => string.Join(", ", names[..^1]) + " and " + names[^1] };
    }

    public static string Describe(string transport) => transport switch
    {
        _ when transport.Equals("WebSockets", StringComparison.OrdinalIgnoreCase) => "WebSockets",
        _ when transport.Equals("ServerSentEvents", StringComparison.OrdinalIgnoreCase) => "Server-Sent Events",
        _ when transport.Equals("LongPolling", StringComparison.OrdinalIgnoreCase) => "Long Polling",
        _ => transport,
    };

    /// <summary>The negotiate address of a hub address: <c>/negotiate</c> after its path, its query kept.</summary>
    public static string NegotiateAddress(string hubAddress)
    {
        var (authority, path, query, _) = RequestUrl.SplitParts(hubAddress.Trim());
        return authority + path.TrimEnd('/') + "/negotiate" + query;
    }

    /// <summary>
    /// The WebSocket address of a hub: ws or wss for http or https, with the connection's <c>id</c> and, when there is
    /// one, the access token as <c>access_token</c>, which is how SignalR sends a token over WebSockets.
    /// </summary>
    public static Uri WebSocketAddress(Uri hub, string? id, string? accessToken)
    {
        var builder = new UriBuilder(hub) { Scheme = hub.Scheme is "https" or "wss" ? "wss" : "ws" };
        if (hub.IsDefaultPort) builder.Port = -1;
        var query = new StringBuilder(builder.Query.TrimStart('?'));
        Append("id", id);
        Append("access_token", accessToken);
        builder.Query = query.ToString();
        return builder.Uri;

        void Append(string name, string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            if (query.Length > 0 && query[^1] != '&') query.Append('&');
            query.Append(name).Append('=').Append(Uri.EscapeDataString(value));
        }
    }

    /// <summary>An address for the log: the access token's value is left out, so a copied log does not carry it.</summary>
    public static string Masked(Uri address)
    {
        var text = address.ToString();
        var start = text.IndexOf("access_token=", StringComparison.Ordinal);
        if (start < 0) return text;
        start += "access_token=".Length;
        var end = text.IndexOf('&', start);
        return text[..start] + "…" + (end < 0 ? "" : text[end..]);
    }

    /// <summary>
    /// Whether an HTTP response is what an ASP.NET Core hub answers to a plain request: <c>400 Connection ID required</c>,
    /// or a negotiate response. The API client then offers to connect to the address as a hub.
    /// </summary>
    public static bool LooksLikeHub(int statusCode, string? body)
    {
        var text = body?.Trim() ?? "";
        if (statusCode == 400 && text.Equals("Connection ID required", StringComparison.Ordinal)) return true;
        if (statusCode is < 200 or >= 300 || !text.StartsWith('{') || !text.Contains("availableTransports", StringComparison.Ordinal)) return false;
        try
        {
            return Parse(text) is { } negotiation && (negotiation.Id is not null || negotiation.Transports.Count > 0);
        }
        catch (ApiRequestException)
        {
            return false;
        }
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
