using System.Text.Json;
using WpfStudio.Api.History;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Streams;
using WpfStudio.Api.Testing;

namespace WpfStudio.Api.Contract;

/// <summary>How a check runs.</summary>
public sealed class ApiContractRunOptions
{
    public ApiContractSourceMode Mode { get; init; } = ApiContractSourceMode.History;
    /// <summary>In <see cref="ApiContractSourceMode.Send"/>, also send requests whose method can change data on the server. Off unless asked for.</summary>
    public bool IncludeUnsafe { get; init; }
    /// <summary>How many findings each response keeps; the rest are counted.</summary>
    public int MaxFindings { get; init; } = ApiContractChecker.MaxFindings;
    /// <summary>The most requests one check looks at; a larger collection is checked up to here and the report says so.</summary>
    public int MaxRequests { get; init; } = MostRequests;

    public const int MostRequests = 1000;
}

/// <summary>Progress of a check: how many requests are done, and the one under way.</summary>
public sealed record ApiContractProgress(int Done, int Total, string? Current);

/// <summary>
/// Checks every request of a collection against a description, in the order the sidebar and the collection runner use. Each
/// request is matched to its operation; then its latest response in the history is checked, or the request is sent now the way
/// the collection runner sends it, with captures carried to the next request on the run's own copies. Only GET, HEAD and OPTIONS
/// are sent unless <see cref="ApiContractRunOptions.IncludeUnsafe"/> says otherwise. What a report holds has the credentials of
/// the requests taken out, as they are for an agent: secret variables show as <c>{{name}}</c>, other credentials as redacted.
/// </summary>
public sealed class ApiContractRunner
{
    /// <summary>The longest expected or actual text a report keeps.</summary>
    public const int MaxFindingText = 300;
    private readonly ApiSender? _sender;
    private readonly Func<ApiRequest, CancellationToken, Task<ApiContractResponse?>>? _history;
    private readonly TimeProvider _time;

    /// <param name="sender">What sends requests in <see cref="ApiContractSourceMode.Send"/>: the collection runner's sender.</param>
    /// <param name="history">The latest response a saved request received, or null when it has none.</param>
    public ApiContractRunner(ApiSender? sender, Func<ApiRequest, CancellationToken, Task<ApiContractResponse?>>? history, TimeProvider? time = null)
    {
        _sender = sender;
        _history = history;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// The latest response of each request in a history store: the newest by when it was received, examples included. The files are
    /// only read: unlike the store's own load, which sets an unreadable file aside, a check leaves the folder as it found it.
    /// </summary>
    public static Func<ApiRequest, CancellationToken, Task<ApiContractResponse?>> FromHistory(ResponseHistoryStore store) => async (request, cancellationToken) =>
    {
        var safe = new string([.. request.Id.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')]);
        var path = Path.Combine(store.Directory, safe + ".json");
        if (safe.Length == 0 || !File.Exists(path)) return null;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);
            var file = await JsonSerializer.DeserializeAsync<ResponseHistoryFile>(stream, ApiJson.Options, cancellationToken).ConfigureAwait(false);
            return file?.Entries.Where(entry => entry is not null).MaxBy(entry => entry.ReceivedAt) is { } latest ? ApiContractResponse.From(latest) : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    };

    /// <summary>Whether a method only reads, and so is sent without <see cref="ApiContractRunOptions.IncludeUnsafe"/>.</summary>
    public static bool IsSafe(string method) => method.Trim().ToUpperInvariant() is "" or "GET" or "HEAD" or "OPTIONS";

    public async Task<ApiContractReport> CheckAsync(ApiContractDocument document, ApiCollection collection, ApiEnvironment? environment, ApiContractRunOptions options,
        IProgress<ApiContractProgress>? progress, CancellationToken cancellationToken)
    {
        if (options.Mode == ApiContractSourceMode.Send && _sender is null) throw new InvalidOperationException("Sending needs a sender.");
        if (options.Mode == ApiContractSourceMode.History && _history is null) throw new InvalidOperationException("Reading the history needs a history.");
        // Copies, taken before the first await on the caller's thread: captures and renewed tokens change only these.
        collection = ApiJson.Clone(collection);
        environment = environment is null ? null : ApiJson.Clone(environment);
        var plan = CollectionRunner.Plan(collection, null);
        var report = new ApiContractReport
        {
            Collection = collection.Name, Description = document.Name, DescriptionVersion = document.Version, Mode = options.Mode, Environment = environment?.Name ?? "",
            StartedAt = _time.GetLocalNow(), Operations = document.OperationList.Count,
        };
        report.Problems.AddRange(document.Problems);
        if (plan.Count > options.MaxRequests) report.Problems.Add($"The collection has {plan.Count} requests; the first {options.MaxRequests} were checked.");
        var started = _time.GetTimestamp();
        var matcher = new ApiContractMatcher(document);
        var checker = new ApiContractChecker(document);
        var called = new HashSet<ApiContractOperation>();
        var target = environment?.Variables ?? collection.Variables;
        var tokenBefore = collection.Auth.OAuth?.Token;
        var requestTokensBefore = plan.Select(entry => entry.Request).DistinctBy(request => request.Id).ToDictionary(request => request.Id, request => request.Auth.OAuth?.Token, StringComparer.Ordinal);
        var total = Math.Min(plan.Count, options.MaxRequests);
        try
        {
            foreach (var (request, folder) in plan.Take(total))
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new ApiContractProgress(report.Results.Count, total, request.Name));
                var variables = new VariableResolver(collection.Variables, environment?.Variables, _time);
                var socket = WebSocketSession.IsWebSocketAddress(request.Url) || WebSocketSession.IsWebSocketAddress(variables.Resolve(request.Url));
                var (operation, path) = socket ? (null, "") : matcher.Match(request, variables);
                if (operation is not null) called.Add(operation);
                report.Results.Add(await CheckOneAsync(request, folder, socket, operation, path, collection, environment, target, checker, options, cancellationToken).ConfigureAwait(false));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            report.Cancelled = true;
        }
        progress?.Report(new ApiContractProgress(report.Results.Count, total, null));
        report.NotCalled.AddRange(document.OperationList.Where(operation => !called.Contains(operation)).Select(operation => operation.Info));
        report.DurationMilliseconds = (long)_time.GetElapsedTime(started).TotalMilliseconds;
        if (collection.Auth.OAuth?.Token is { } token && !ReferenceEquals(token, tokenBefore)) report.CollectionToken = token;
        foreach (var (request, _) in plan)
            if (request.Auth is { Kind: AuthKind.OAuth2, OAuth.Token: { } renewed } && !ReferenceEquals(renewed, requestTokensBefore[request.Id])) report.RequestTokens[request.Id] = renewed;
        return report;
    }

    private async Task<ApiContractRequestResult> CheckOneAsync(ApiRequest request, string folder, bool socket, ApiContractOperation? operation, string path, ApiCollection collection, ApiEnvironment? environment,
        List<KeyValue> target, ApiContractChecker checker, ApiContractRunOptions options, CancellationToken cancellationToken)
    {
        var method = ApiContractMatcher.MethodOf(request);
        var redactor = new AgentRedactor();
        redactor.Learn(request, collection, collection.Variables, environment?.Variables);
        // The application's proxy password, as an agent's send takes it out: an error message can carry it.
        if (_sender is not null) redactor.LearnCredential(_sender.ProxyFor(request, collection).Configuration.Password);
        ApiContractRequestResult Result(IReadOnlyList<ApiContractFinding> findings, int omitted = 0, string? notChecked = null, ApiContractResponse? response = null) => new()
        {
            RequestId = request.Id, Name = request.Name, Folder = folder, Method = method, Url = redactor.Clean(request.Url), Operation = operation?.Info,
            StatusCode = response?.StatusCode, ReceivedAt = response?.ReceivedAt,
            Findings = [.. findings.Select(finding => finding with { Expected = Clean(redactor, finding.Expected), Actual = Clean(redactor, finding.Actual) })],
            FindingsOmitted = omitted, NotChecked = notChecked is null ? null : redactor.Clean(notChecked),
        };

        if (socket) return Result([], notChecked: "A WebSocket request has no response the description can describe.");
        if (operation is null)
            return Result([new("operation", "operation", "an operation of the description", $"{method} {path}: not in the description", ApiContractSeverity.Error)]);

        ApiContractResponse? response;
        if (options.Mode == ApiContractSourceMode.History)
        {
            response = await _history!(request, cancellationToken).ConfigureAwait(false);
            if (response is null) return Result([], notChecked: "No response in its history. Send it in the API client, or check with Send each request now.");
        }
        else
        {
            if (!IsSafe(method) && !options.IncludeUnsafe)
                return Result([], notChecked: $"Not sent: a {method} can change data on its server. Tick Also send requests that change data to send it.");
            ApiResponse sent;
            try
            {
                sent = await _sender!.SendAsync(request, collection, environment, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is ApiRequestException or IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                redactor.LearnAfterSend(request, collection, collection.Variables, environment?.Variables, null, null);
                return Result([new("operation", "send", "a response", "could not be sent: " + exception.Message, ApiContractSeverity.Error)]);
            }
            // As the collection runner does: what one request captures is there for the next, on the run's copy.
            var checks = ResponseChecks.Evaluate(request, sent, new VariableResolver(collection.Variables, environment?.Variables, _time));
            var captures = ResponseChecks.Apply(checks.Captures, target, out _);
            redactor.LearnAfterSend(request, collection, collection.Variables, environment?.Variables, sent, captures);
            response = ApiContractResponse.From(sent) with { ReceivedAt = _time.GetLocalNow() };
        }
        var sink = checker.Check(operation, method, response, options.MaxFindings);
        return Result(sink.Findings, sink.Omitted, response: response);
    }

    private static string Clean(AgentRedactor redactor, string text)
    {
        var clean = redactor.Clean(text);
        return clean.Length > MaxFindingText ? clean[..MaxFindingText] + "…" : clean;
    }
}
