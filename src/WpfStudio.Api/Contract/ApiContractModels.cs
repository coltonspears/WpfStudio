using WpfStudio.Api.History;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Contract;

public enum ApiContractSeverity { Error, Warning }

/// <summary>
/// One way a response differs from its description. <paramref name="Path"/> is a JSON pointer into the body (empty for the
/// body itself), or a word for what is not in the body: <c>status</c>, <c>content-type</c>, <c>headers/Name</c>, <c>operation</c>.
/// </summary>
public sealed record ApiContractFinding(string Path, string Rule, string Expected, string Actual, ApiContractSeverity Severity)
{
    /// <summary>The path as a person reads it: "(body)" rather than an empty pointer.</summary>
    public string Where => Path.Length == 0 ? "(body)" : Path;
}

/// <summary>How one request of the collection fared.</summary>
public enum ApiContractOutcome { Passed, Warning, Failed, NotChecked }

/// <summary>Where the responses come from: what the API client's history kept, which sends nothing, or a request sent now.</summary>
public enum ApiContractSourceMode { History, Send }

/// <summary>A documented operation, as a report names it.</summary>
public sealed record ApiContractOperationInfo(string Method, string Path, string? OperationId, string? Summary, bool Deprecated)
{
    public string Label => Method + " " + Path;
}

/// <summary>
/// A response as the check reads it, whether it came from the history or was received now. A <paramref name="BodyNote"/>
/// says the body is not all here (cut at a size limit, or binary and not kept), so it is not held against a schema.
/// </summary>
public sealed record ApiContractResponse(int StatusCode, string? MediaType, IReadOnlyList<KeyValue> Headers, string Body, string? BodyNote, DateTimeOffset? ReceivedAt = null)
{
    public static ApiContractResponse From(ResponseRecord record) =>
        new(record.StatusCode, record.MediaType, record.Headers, record.Body, record.BodyNote, record.ReceivedAt);

    public static ApiContractResponse From(ApiResponse response) =>
        new(response.StatusCode, response.MediaType, response.Headers, response.Text, response.Truncated ? $"Only the first {ApiSender.MaxBodyBytes / (1024 * 1024)} MB of the body were received." : null);
}

/// <summary>One request of the collection: the operation it calls, the response that was checked, and what was found.</summary>
public sealed class ApiContractRequestResult
{
    public string RequestId { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>The folders that lead to the request, joined with " / "; empty at the top of the collection.</summary>
    public string Folder { get; init; } = "";
    public string Method { get; init; } = "";
    /// <summary>The address as saved, with its <c>{{variables}}</c> and without any credential written into it, so a report can be handed on.</summary>
    public string Url { get; init; } = "";
    /// <summary>The documented operation the request calls; null when it calls none.</summary>
    public ApiContractOperationInfo? Operation { get; init; }
    public int? StatusCode { get; init; }
    /// <summary>When the response that was checked was received; null when none was.</summary>
    public DateTimeOffset? ReceivedAt { get; init; }
    public IReadOnlyList<ApiContractFinding> Findings { get; init; } = [];
    /// <summary>Findings past the cap that are counted but not listed.</summary>
    public int FindingsOmitted { get; init; }
    /// <summary>Why the request was not checked, such as no response in its history; null when it was.</summary>
    public string? NotChecked { get; init; }

    public int Errors => Findings.Count(finding => finding.Severity == ApiContractSeverity.Error);
    public int Warnings => Findings.Count - Errors;
    public int FindingCount => Findings.Count + FindingsOmitted;

    public ApiContractOutcome Outcome =>
        Errors > 0 ? ApiContractOutcome.Failed
        : NotChecked is not null ? ApiContractOutcome.NotChecked
        : Warnings > 0 || FindingsOmitted > 0 ? ApiContractOutcome.Warning
        : ApiContractOutcome.Passed;
}

/// <summary>A whole check: every request of a collection held against one description, and the operations nothing calls.</summary>
public sealed class ApiContractReport
{
    public string Collection { get; init; } = "";
    /// <summary>The description's file name, or what stands for it.</summary>
    public string Description { get; init; } = "";
    /// <summary>"OpenAPI 3.1.0".</summary>
    public string DescriptionVersion { get; init; } = "";
    public ApiContractSourceMode Mode { get; init; }
    public string Environment { get; init; } = "";
    public DateTimeOffset StartedAt { get; init; }
    public long DurationMilliseconds { get; set; }
    public bool Cancelled { get; set; }
    public List<ApiContractRequestResult> Results { get; } = [];
    /// <summary>Documented operations that no request of the collection calls.</summary>
    public List<ApiContractOperationInfo> NotCalled { get; } = [];
    /// <summary>How many operations the description documents.</summary>
    public int Operations { get; init; }
    /// <summary>What could not be read in the description, such as a reference that was not followed.</summary>
    public List<string> Problems { get; } = [];
    /// <summary>A token the collection's OAuth 2.0 sign-in obtained while sending, for the caller to keep.</summary>
    public OAuthToken? CollectionToken { get; set; }
    /// <summary>Tokens that requests with their own OAuth 2.0 sign-in obtained while sending, by request id, for the caller to keep.</summary>
    public Dictionary<string, OAuthToken> RequestTokens { get; } = new(StringComparer.Ordinal);

    public int Passed => Results.Count(result => result.Outcome == ApiContractOutcome.Passed);
    public int WithWarnings => Results.Count(result => result.Outcome == ApiContractOutcome.Warning);
    public int Failed => Results.Count(result => result.Outcome == ApiContractOutcome.Failed);
    public int NotChecked => Results.Count(result => result.Outcome == ApiContractOutcome.NotChecked);

    /// <summary>"12 requests: 9 passed, 1 with warnings, 2 failed · 3 of 15 operations not called".</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string> { $"{Passed} passed" };
            if (WithWarnings > 0) parts.Add($"{WithWarnings} with warnings");
            if (Failed > 0) parts.Add($"{Failed} failed");
            if (NotChecked > 0) parts.Add($"{NotChecked} not checked");
            var coverage = Operations == 0 ? "no operations documented" : NotCalled.Count == 0 ? $"all {Operations} operations called" : $"{NotCalled.Count} of {Operations} operations not called";
            return $"{Results.Count} request{(Results.Count == 1 ? "" : "s")}: {string.Join(", ", parts)} · {coverage}" + (Cancelled ? " · cancelled" : "");
        }
    }
}
