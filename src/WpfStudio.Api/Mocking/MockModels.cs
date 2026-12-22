using WpfStudio.Api.Models;

namespace WpfStudio.Api.Mocking;

/// <summary>Which of a route's responses a request gets.</summary>
public enum MockResponseRule
{
    /// <summary>Always the first.</summary>
    First,
    /// <summary>Each in turn, starting again after the last.</summary>
    Sequence,
    /// <summary>The one named, or with the status code given, by the request's <c>x-mock-response</c> header; the first otherwise.</summary>
    ByHeader,
}

/// <summary>One canned answer: a status, headers, a body with <c>{{variables}}</c>, and how long to wait before sending it.</summary>
public sealed class MockResponse
{
    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }

    /// <summary>What <c>x-mock-response</c> picks it by, such as "Not found".</summary>
    public string Name { get; set; } = "";
    public int StatusCode { get; set; } = 200;
    public string ContentType { get; set; } = "application/json";
    public List<KeyValue> Headers { get; set; } = [];
    public string Body { get; set; } = "";
    public int DelayMilliseconds { get; set; }
}

/// <summary>
/// A method and a path template such as <c>/orders/{id}</c>, with optional query and header conditions, and the
/// responses it answers with.
/// </summary>
public sealed class MockRoute
{
    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }

    public string Id { get; set; } = ApiRequest.NewId();
    public bool Enabled { get; set; } = true;
    /// <summary>An HTTP method, or <see cref="MockRouter.AnyMethod"/> for every method.</summary>
    public string Method { get; set; } = "GET";
    public string Path { get; set; } = "/";
    /// <summary>Query parameters the request must carry; an empty value only asks for the parameter to be there.</summary>
    public List<KeyValue> Query { get; set; } = [];
    /// <summary>Headers the request must carry; an empty value only asks for the header to be there.</summary>
    public List<KeyValue> Headers { get; set; } = [];
    public MockResponseRule Rule { get; set; } = MockResponseRule.First;
    public List<MockResponse> Responses { get; set; } = [];
    /// <summary>Where the route came from, such as a collection's name; empty for one added by hand.</summary>
    public string Source { get; set; } = "";
    /// <summary>The saved request or OpenAPI operation it was made from, for the user's reference.</summary>
    public string Name { get; set; } = "";
}

/// <summary>The mock server's routes and settings, saved in a file of its own beside the API client's collections.</summary>
public sealed class MockDefinition
{
    public const string FileName = "mock-server.json";

    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }

    /// <summary>The port to listen on; 0 lets the system choose a free one each time.</summary>
    public int Port { get; set; }
    /// <summary>Answers CORS preflight requests and allows any origin, so a page in a browser can call the mock.</summary>
    public bool Cors { get; set; }
    /// <summary>The environment whose variables fill in <c>{{name}}</c> in responses, and that "Use in environment" changes.</summary>
    public string? EnvironmentId { get; set; }
    /// <summary>The variable "Use in environment" sets to the mock's address.</summary>
    public string BaseUrlVariable { get; set; } = "baseUrl";
    public List<MockRoute> Routes { get; set; } = [];
}

/// <summary>A request the mock server received, and how it answered.</summary>
/// <param name="Route">The route that answered, as "GET /orders/{id}", or null when none matched.</param>
/// <param name="Body">The start of the body as text, at most <see cref="MockServerOptions.LogBodyLimit"/> characters.</param>
/// <param name="Problem">Why the request could not be read, for a malformed one.</param>
public sealed record MockLogEntry(DateTimeOffset Time, string Method, string Target, string? Route, int StatusCode, long DurationMilliseconds,
    IReadOnlyList<KeyValue> Headers, string Body, long BodyLength, string? Problem = null);
