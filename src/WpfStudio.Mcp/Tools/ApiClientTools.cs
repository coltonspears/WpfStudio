using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace WpfStudio.Mcp.Tools;

/// <summary>A saved request of the API client. <paramref name="Url"/> is as saved, with its {{variables}} unresolved.</summary>
public sealed record StudioApiRequest(string Id, string Name, string Method, string Url, string Collection, string? Folder, int Tests);

/// <param name="Active">The environment the API client sends with now; null when none is chosen.</param>
public sealed record StudioApiCatalog(IReadOnlyList<StudioApiRequest> Requests, IReadOnlyList<string> Environments, string? Active);

public sealed record StudioApiHeader(string Name, string Value);

public sealed record StudioApiTest(string Name, bool Passed, string? Message);

/// <summary>
/// What a sent request brought back, with secrets already replaced by their {{variable}} names as the API client's export does.
/// <paramref name="Error"/> is set instead of a status when the request could not be sent.
/// </summary>
/// <param name="Captured">Names of the variables the request's captures set.</param>
public sealed record StudioApiResponse(string Method, string Address, int? Status, string? Reason, long ElapsedMilliseconds, IReadOnlyList<StudioApiHeader> Headers,
    string? MediaType, string? Body, bool BodyTruncated, IReadOnlyList<StudioApiTest> Tests, IReadOnlyList<string> Captured, IReadOnlyList<string> Warnings, string? Error);

/// <summary>The IDE's API client: its saved collections and environments. Every member may be called from any thread.</summary>
public interface IApiClientHost
{
    Task<StudioApiCatalog> GetRequestsAsync(CancellationToken cancellationToken);
    /// <summary>
    /// Sends a saved request as the API client's Send does, with the named environment (null for the active one, an empty name for none),
    /// runs its tests, stores what its captures set, and records it in the history. Before anything is sent, the host passes the saved
    /// request's method to <paramref name="refusal"/>; when that returns a sentence, nothing is sent and the host throws it.
    /// </summary>
    /// <param name="refusal">Given the saved request's method as saved, why it may not be sent, or null when it may.</param>
    /// <exception cref="InvalidOperationException">No saved request has that id, no environment that name, or <paramref name="refusal"/> refused it; the message says which.</exception>
    Task<StudioApiResponse> SendAsync(string requestId, string? environment, Func<string, string?> refusal, CancellationToken cancellationToken);
}

public sealed record ApiRequestRow(string Id, string Name, string Method, string Url, string Collection, string? Folder = null, int? Tests = null);

public sealed record ApiRequestList(int Total, IReadOnlyList<ApiRequestRow> Requests, IReadOnlyList<string> Environments, string? ActiveEnvironment = null, int? NextOffset = null, string? Note = null);

public sealed record ApiHeaderRow(string Name, string Value);

public sealed record ApiTestRow(string Name, bool Passed, string? Message = null);

/// <param name="Body">The response body as text, cut to maxBodyChars; secrets the environment holds are replaced by their {{name}}.</param>
public sealed record ApiSendResult(string Request, string Method, string Address, int? Status = null, string? Reason = null, long ElapsedMilliseconds = 0,
    IReadOnlyList<ApiHeaderRow>? Headers = null, string? MediaType = null, string? Body = null, bool BodyTruncated = false,
    IReadOnlyList<ApiTestRow>? Tests = null, int? TestsFailed = null, IReadOnlyList<string>? Captured = null, IReadOnlyList<string>? Warnings = null, string? Error = null);

/// <summary>Listing and sending the saved requests of the IDE's API client.</summary>
public sealed class ApiClientToolProvider(IApiClientHost host) : IMcpToolProvider
{
    public string Id => "api-client";
    public string Title => "API client";
    public string Summary => "List the saved requests and environments of the IDE's API client, and send one to see its status, headers, body and test results, with secrets left out.";

    public string Instructions =>
        """
        api_requests_list lists the API client's saved requests with their ids, and its environments. api_send sends one by id with an environment, runs its tests and returns the response. Secret variable values and credential headers are never returned: they show as {{name}} or as redacted. api_send is offered when the user lets agents control WpfStudio, but only a GET, HEAD or OPTIONS request is sent at that level: any other method can change data on its server and needs the Start programs level as well. An agent cannot name a server or set a variable: the saved request and the user's environment decide where a request goes.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new ApiClientTools(host, options));
}

internal sealed class ApiClientTools(IApiClientHost host, StudioMcpOptions options)
{
    internal const string Redacted = "(redacted)";

    /// <summary>
    /// Why a saved request with this method may not be sent with the current levels, or null when it may. GET, HEAD and OPTIONS only read and
    /// are sent at Control, the level the tool is listed at; any other method can change data on its server and needs Start programs as well.
    /// </summary>
    internal static string? Refusal(string method, bool allowsLaunch)
    {
        string verb = (method ?? "").Trim().ToUpperInvariant();
        if (verb is "GET" or "HEAD" or "OPTIONS" || allowsLaunch) return null;
        return $"This request is a {(verb.Length == 0 ? "(no method)" : verb)} and can change data on its server, so it was not sent. Only GET, HEAD and OPTIONS requests are sent at the Control level; the user can allow other methods under Settings > Agents by turning on Start programs.";
    }

    [McpServerTool(Name = "api_requests_list", Title = "List the saved API requests", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the saved requests of the IDE's API client: id, name, method, URL as saved (with its {{variables}}), collection, folder and how many tests it has, and the names of the environments with the active one. Pass an id and an environment to api_send.")]
    public async Task<ApiRequestList> List(
        [Description("Only requests whose name, URL, collection or folder contains this text.")] string? text = null,
        [Description("Skip this many requests; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many requests, 1 to 500.")] int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var catalog = await host.GetRequestsAsync(cancellationToken).ConfigureAwait(false);
        string wanted = (text ?? "").Trim();
        var matching = catalog.Requests.Where(r => wanted.Length == 0 || r.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase) || r.Url.Contains(wanted, StringComparison.OrdinalIgnoreCase)
            || r.Collection.Contains(wanted, StringComparison.OrdinalIgnoreCase) || (r.Folder?.Contains(wanted, StringComparison.OrdinalIgnoreCase) ?? false)).ToArray();
        var (page, next) = ToolInput.Page(matching, offset, limit, 500);
        return new(matching.Length, [.. page.Select(r => new ApiRequestRow(r.Id, r.Name, r.Method, ToolInput.Clip(r.Url, 1000) ?? "", r.Collection, r.Folder, r.Tests == 0 ? null : r.Tests))],
            catalog.Environments, catalog.Active, next,
            catalog.Requests.Count == 0 ? "The API client has no saved requests. The user makes them in View > API client." : matching.Length == 0 ? "No request matches." : null);
    }

    [McpServerTool(Name = "api_send", Title = "Send a saved API request", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = true, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Sends a saved request of the IDE's API client, as its Send button does, with the variables of the named environment: the request goes to the server its saved URL and the environment point to. A GET, HEAD or OPTIONS request is sent at the Control level; any other method (POST, PUT, PATCH, DELETE…) can change data on its server and is sent only when the user has also turned on Start programs, otherwise it is refused before anything is sent. Returns the status, the response headers, the body as text cut to maxBodyChars, the results of the request's tests and the names of the variables its captures set; the request is added to the API client's history. Secret variable values and credential headers (Authorization, cookies, API keys, tokens) are never returned: they show as {{name}} or (redacted).")]
    public async Task<ApiSendResult> Send(
        [Description("The request's id, as api_requests_list prints it.")] string requestId,
        [Description("The environment to resolve {{variables}} with, by name. Omit for the API client's active one; 'none' for no environment.")] string? environment = null,
        [Description("At most this many characters of the body, 0 to 100,000.")] int maxBodyChars = 20_000,
        CancellationToken cancellationToken = default)
    {
        string id = (requestId ?? "").Trim();
        if (id.Length == 0) throw new McpException("Give the request's id; api_requests_list lists them.");
        string? named = string.IsNullOrWhiteSpace(environment) ? null : environment.Trim().Equals("none", StringComparison.OrdinalIgnoreCase) ? "" : environment.Trim();
        var response = await host.SendAsync(id, named, method => Refusal(method, options.Allows(McpAccess.Launch)), cancellationToken).ConfigureAwait(false);
        maxBodyChars = Math.Clamp(maxBodyChars, 0, 100_000);
        string? body = response.Body is null ? null : maxBodyChars == 0 ? null : ToolInput.Clip(response.Body, maxBodyChars);
        int failed = response.Tests.Count(t => !t.Passed);
        return new(id, response.Method, ToolInput.Clip(response.Address, 2000) ?? "", response.Status, response.Reason, response.ElapsedMilliseconds,
            response.Headers.Count == 0 ? null : [.. response.Headers.Take(100).Select(h => new ApiHeaderRow(h.Name, Header(h.Name, h.Value)))],
            response.MediaType, body, response.BodyTruncated || (response.Body is not null && body?.Length != response.Body.Length),
            response.Tests.Count == 0 ? null : [.. response.Tests.Take(200).Select(t => new ApiTestRow(t.Name, t.Passed, ToolInput.Clip(t.Message, 500)))],
            response.Tests.Count == 0 ? null : failed,
            response.Captured.Count == 0 ? null : response.Captured, response.Warnings.Count == 0 ? null : response.Warnings, response.Error);
    }

    /// <summary>
    /// A header's value, or <see cref="Redacted"/> for a header that carries a credential. The host redacts what it knows to be secret; this
    /// rule, the one the API client's export uses for header names, holds even when a server echoes a credential the host did not know of.
    /// </summary>
    internal static string Header(string name, string value) => IsSensitive(name) ? Redacted : ToolInput.Clip(value, 2000) ?? "";

    internal static bool IsSensitive(string name)
    {
        string lower = name.ToLowerInvariant();
        return lower is "authorization" or "proxy-authorization" or "cookie" or "set-cookie" or "www-authenticate" or "proxy-authenticate"
            || lower.Contains("key", StringComparison.Ordinal) || lower.Contains("token", StringComparison.Ordinal) || lower.Contains("secret", StringComparison.Ordinal)
            || lower.Contains("password", StringComparison.Ordinal) || lower.Contains("session", StringComparison.Ordinal) || lower.Contains("auth", StringComparison.Ordinal)
            || lower.Contains("signature", StringComparison.Ordinal) || lower.Contains("credential", StringComparison.Ordinal);
    }
}
