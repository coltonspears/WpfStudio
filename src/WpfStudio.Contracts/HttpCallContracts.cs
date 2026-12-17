namespace WpfStudio.Contracts;

/// <summary>What a piece of code found by <see cref="IWorkspaceRpc.FindHttpCallsAsync"/> is.</summary>
public enum HttpCallKind
{
    /// <summary>An outgoing call on an HttpClient: GetAsync, PostAsJsonAsync, SendAsync and the like.</summary>
    ClientCall,
    /// <summary>A method of a Refit-style interface, such as <c>[Get("/users/{id}")]</c>.</summary>
    ClientInterface,
    /// <summary>An ASP.NET Core controller action: <c>[HttpGet("…")]</c> under the controller's <c>[Route]</c>.</summary>
    ControllerAction,
    /// <summary>An ASP.NET Core minimal API endpoint: <c>app.MapGet("…")</c>, in its route groups.</summary>
    MinimalApi,
}

/// <param name="MaxResults">The search stops after this many; the result then says it was cut short.</param>
public sealed record HttpCallSearchRequest(int MaxResults = 2000);

/// <summary>
/// One outgoing call or declared endpoint. <paramref name="Url"/> is a template the API client can send: values the code
/// fills in are <c>{{name}}</c> variables, route parameters are <c>{name}</c>, and an address with no known server starts
/// with <c>{{baseUrl}}</c>. <paramref name="Line"/> and <paramref name="Column"/> are one-based.
/// </summary>
public sealed record HttpCallEntry(HttpCallKind Kind, string Method, string Url, string Name, string ProjectPath, string ProjectName, string Path, int Line, int Column, string Code);

/// <param name="Truncated">The search stopped at <see cref="HttpCallSearchRequest.MaxResults"/>.</param>
public sealed record HttpCallSearchResult(IReadOnlyList<HttpCallEntry> Calls, bool Truncated, string? Status = null);
