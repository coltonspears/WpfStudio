using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Testing;

/// <summary>How a collection or folder is run.</summary>
public sealed class RunOptions
{
    public const int MaxIterations = 1000;
    public const int MaxDelayMilliseconds = 600_000;

    /// <summary>How many times the whole list of requests is sent.</summary>
    public int Iterations { get; set; } = 1;
    /// <summary>The pause between two requests, so a rate-limited server is not flooded.</summary>
    public int DelayMilliseconds { get; set; }
    /// <summary>Stop at the first request that fails a test or cannot be sent.</summary>
    public bool StopOnFailure { get; set; }
    /// <summary>
    /// A data file: each of its rows in <see cref="DataRows"/> is one pass, in place of <see cref="Iterations"/>, and its
    /// columns are variables for that pass's requests. <see cref="ApiDataRunPass"/> gives their order among the others.
    /// </summary>
    public ApiDataRunFile? Data { get; set; }
    /// <summary>The rows of <see cref="Data"/> to send, by index and in this order; null sends every row.</summary>
    public IReadOnlyList<int>? DataRows { get; set; }
}

public enum RunOutcome { Passed, Failed, Error }

/// <summary>One request of a run: what came back, and how its tests and captures went.</summary>
public sealed class RequestRunResult
{
    public int Iteration { get; init; } = 1;
    /// <summary>The data file row of this pass, by index from 0 (people see row DataRowIndex + 1); null in a run without one.</summary>
    public int? DataRowIndex { get; init; }
    public string RequestId { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>The folders that lead to the request, joined with " / "; empty at the top of the collection.</summary>
    public string Folder { get; init; } = "";
    public string Method { get; init; } = "";
    /// <summary>The address as typed, with its <c>{{variables}}</c>: a report can be handed on without the values that filled them.</summary>
    public string Url { get; init; } = "";
    public int? StatusCode { get; init; }
    public string ReasonPhrase { get; init; } = "";
    public long ElapsedMilliseconds { get; init; }
    public long BodyBytes { get; init; }
    /// <summary>Why no response arrived; null when one did.</summary>
    public string? Error { get; init; }
    public IReadOnlyList<TestResult> Tests { get; init; } = [];
    public IReadOnlyList<CaptureResult> Captures { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>Failed when a test failed, Error when the request could not be sent. A request without tests passes with any response.</summary>
    public RunOutcome Outcome => Error is not null ? RunOutcome.Error : Tests.Any(test => !test.Passed) ? RunOutcome.Failed : RunOutcome.Passed;
    public int TestsPassed => Tests.Count(test => test.Passed);
    public int TestsFailed => Tests.Count - TestsPassed;
}

/// <summary>A finished, stopped or cancelled run.</summary>
public sealed class RunReport
{
    public string Collection { get; init; } = "";
    /// <summary>The folder that was run, or empty for the whole collection.</summary>
    public string Folder { get; init; } = "";
    public string Environment { get; init; } = "";
    public DateTimeOffset StartedAt { get; init; }
    public long DurationMilliseconds { get; set; }
    public int Iterations { get; init; } = 1;
    /// <summary>The data file whose rows were the passes, or null: reports write each row's values beside its results.</summary>
    public ApiDataRunFile? Data { get; init; }
    /// <summary>Requests the run set out to send: the requests times the iterations.</summary>
    public int Planned { get; init; }
    public List<RequestRunResult> Results { get; } = [];
    public bool Cancelled { get; set; }
    public bool StoppedOnFailure { get; set; }
    /// <summary>
    /// The variables captures set during the run, with their last values. The run works on its own copy of the
    /// variables; the caller stores these where captures go.
    /// </summary>
    public List<KeyValue> CapturedVariables { get; } = [];
    /// <summary>A token the collection's OAuth 2.0 sign-in obtained during the run, for the caller to keep.</summary>
    public OAuthToken? CollectionToken { get; set; }
    /// <summary>
    /// Tokens that requests with their own OAuth 2.0 sign-in obtained or renewed during the run, by request id, for the
    /// caller to keep: a server that rotates refresh tokens has already spent the old one.
    /// </summary>
    public Dictionary<string, OAuthToken> RequestTokens { get; } = new(StringComparer.Ordinal);

    public int Passed => Results.Count(result => result.Outcome == RunOutcome.Passed);
    public int Failed => Results.Count(result => result.Outcome == RunOutcome.Failed);
    public int Errors => Results.Count(result => result.Outcome == RunOutcome.Error);
    public int NotRun => Math.Max(0, Planned - Results.Count);
    public int Tests => Results.Sum(result => result.Tests.Count);
    public int TestsPassed => Results.Sum(result => result.TestsPassed);
    public int TestsFailed => Tests - TestsPassed;
    public bool Succeeded => Failed == 0 && Errors == 0 && !Cancelled && NotRun == 0;

    /// <summary>"12 requests: 10 passed, 1 failed, 1 could not be sent · 30 of 32 tests passed · 2.4 s".</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string> { $"{Passed} passed" };
            if (Failed > 0) parts.Add($"{Failed} failed");
            if (Errors > 0) parts.Add($"{Errors} could not be sent");
            if (NotRun > 0) parts.Add($"{NotRun} not run");
            var tests = Tests == 0 ? "no tests" : $"{TestsPassed} of {Tests} tests passed";
            var state = Cancelled ? " · cancelled" : StoppedOnFailure ? " · stopped at the first failure" : "";
            return $"{Results.Count} request{(Results.Count == 1 ? "" : "s")}: {string.Join(", ", parts)} · {tests} · {DurationMilliseconds / 1000d:0.0} s{state}";
        }
    }
}

/// <summary>Progress of a run: the request about to be sent, or the result of the one that just finished.</summary>
public sealed record RunProgress(int Completed, int Planned, string? Starting, RequestRunResult? Result);

/// <summary>
/// Sends the requests of a collection or folder in the order the sidebar shows them, each with its tests and captures,
/// so that what one request captures is there for the next. The run works on copies of the collection and environment
/// it is given: nothing the caller holds changes while it runs, and the report says which variables to store.
/// </summary>
public sealed class CollectionRunner(ApiSender sender, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>The requests a run sends, in order: at each level the folders first, then the requests, as the sidebar lists them.</summary>
    public static IReadOnlyList<(ApiRequest Request, string Folder)> Plan(ApiCollection collection, ApiFolder? folder)
    {
        var plan = new List<(ApiRequest, string)>();
        if (folder is null) Walk(collection.Folders, collection.Requests, "");
        else Walk(folder.Folders, folder.Requests, PathTo(collection.Folders, folder, "") ?? folder.Name);
        return plan;

        void Walk(List<ApiFolder> folders, List<ApiRequest> requests, string path)
        {
            foreach (var child in folders) Walk(child.Folders, child.Requests, path.Length == 0 ? child.Name : path + " / " + child.Name);
            foreach (var request in requests) plan.Add((request, path));
        }
    }

    private static string? PathTo(List<ApiFolder> folders, ApiFolder target, string path)
    {
        foreach (var child in folders)
        {
            var here = path.Length == 0 ? child.Name : path + " / " + child.Name;
            if (child.Id == target.Id) return here;
            if (PathTo(child.Folders, target, here) is { } found) return found;
        }
        return null;
    }

    public async Task<RunReport> RunAsync(ApiCollection collection, ApiFolder? folder, ApiEnvironment? environment, RunOptions options, IProgress<RunProgress>? progress, CancellationToken cancellationToken)
    {
        // Copied before the first await, on the caller's thread: the run then owns everything it reads and writes.
        collection = ApiJson.Clone(collection);
        environment = environment is null ? null : ApiJson.Clone(environment);
        if (folder is not null) folder = Find(collection.Folders, folder.Id) ?? throw new ArgumentException("The folder is not in the collection.", nameof(folder));
        var plan = Plan(collection, folder);
        // With a data file each chosen row is one pass. Its variables, lowest first: the collection's, the environment's
        // (with what earlier passes captured), the row's values, then what this pass's own requests captured.
        var data = options.Data;
        var rows = data is null ? null : (options.DataRows ?? Enumerable.Range(0, data.Rows.Count).ToArray()).Where(row => row >= 0 && row < data.Rows.Count).Take(RunOptions.MaxIterations).ToArray();
        var iterations = rows?.Length ?? Math.Clamp(options.Iterations, 1, RunOptions.MaxIterations);
        var checksStatus = data is null ? null : StatusChecked(data, plan, collection, environment);
        var delay = Math.Clamp(options.DelayMilliseconds, 0, RunOptions.MaxDelayMilliseconds);
        var report = new RunReport
        {
            Collection = collection.Name, Folder = folder is null ? "" : PathTo(collection.Folders, folder, "") ?? folder.Name,
            Environment = environment?.Name ?? "", StartedAt = _time.GetLocalNow(), Iterations = iterations, Planned = plan.Count * iterations, Data = data,
        };
        var started = _time.GetTimestamp();
        var target = environment?.Variables ?? collection.Variables;
        var captured = new HashSet<string>(StringComparer.Ordinal);
        // The token objects, not their text: the sender stores a new object for every token it gets, and a renewal can
        // return the same access token with a new refresh token or a later expiry.
        var tokenBefore = collection.Auth.OAuth?.Token;
        var requestTokensBefore = plan.Select(entry => entry.Request).DistinctBy(request => request.Id).ToDictionary(request => request.Id, request => request.Auth.OAuth?.Token, StringComparer.Ordinal);
        var first = true;
        try
        {
            for (var iteration = 1; iteration <= iterations && !report.StoppedOnFailure; iteration++)
            {
                var pass = rows is null ? null : new ApiDataRunPass(data!, data!.Rows[rows[iteration - 1]]);
                foreach (var (request, path) in plan)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!first && delay > 0) await Task.Delay(TimeSpan.FromMilliseconds(delay), _time, cancellationToken).ConfigureAwait(false);
                    first = false;
                    progress?.Report(new RunProgress(report.Results.Count, report.Planned, request.Name, null));
                    var result = await RunOneAsync(request, path, iteration, collection, environment, target, captured, pass, checksStatus?.Contains(request.Id) == true, cancellationToken).ConfigureAwait(false);
                    report.Results.Add(result);
                    progress?.Report(new RunProgress(report.Results.Count, report.Planned, null, result));
                    if (options.StopOnFailure && result.Outcome != RunOutcome.Passed)
                    {
                        report.StoppedOnFailure = report.Results.Count < report.Planned;
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            report.Cancelled = true;
        }
        report.DurationMilliseconds = (long)_time.GetElapsedTime(started).TotalMilliseconds;
        report.CapturedVariables.AddRange(target.Where(variable => captured.Contains(variable.Key.Trim())).Select(ApiJson.Clone));
        if (collection.Auth.OAuth?.Token is { } token && !ReferenceEquals(token, tokenBefore)) report.CollectionToken = token;
        foreach (var (request, _) in plan)
            if (request.Auth is { Kind: AuthKind.OAuth2, OAuth.Token: { } renewed } && !ReferenceEquals(renewed, requestTokensBefore[request.Id])) report.RequestTokens[request.Id] = renewed;
        return report;
    }

    private async Task<RequestRunResult> RunOneAsync(ApiRequest request, string path, int iteration, ApiCollection collection, ApiEnvironment? environment, List<KeyValue> target, HashSet<string> captured, ApiDataRunPass? pass, bool checkStatus, CancellationToken cancellationToken)
    {
        // A data run sends each request with the row's values over the environment; see ApiDataRunPass for the order.
        var sendWith = pass is null ? environment : pass.Environment(environment);
        var row = pass?.Row.Index;
        ApiResponse response;
        try
        {
            response = await sender.SendAsync(request, collection, sendWith, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ApiRequestException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return new RequestRunResult { Iteration = iteration, DataRowIndex = row, RequestId = request.Id, Name = request.Name, Folder = path, Method = request.Method, Url = request.Url, Error = exception.Message };
        }
        var variables = new VariableResolver(collection.Variables, sendWith?.Variables, _time);
        var outcome = ResponseChecks.Evaluate(request, response, variables);
        var tests = outcome.Tests;
        if (checkStatus && pass?.CheckStatus(response, variables) is { } status) tests = [.. tests, status];
        var captures = ResponseChecks.Apply(outcome.Captures, target, out _);
        foreach (var capture in captures.Where(capture => capture.Captured))
        {
            captured.Add(capture.Capture.Variable.Trim());
            pass?.Captured(capture.Capture.Variable.Trim());
        }
        return new RequestRunResult
        {
            Iteration = iteration, DataRowIndex = row, RequestId = request.Id, Name = request.Name, Folder = path, Method = request.Method, Url = request.Url,
            StatusCode = response.StatusCode, ReasonPhrase = response.ReasonPhrase, ElapsedMilliseconds = response.ElapsedMilliseconds, BodyBytes = response.Body.LongLength,
            Tests = tests, Captures = captures, Warnings = response.Warnings,
        };
    }

    /// <summary>
    /// The requests the expectedStatus column checks: those that use one of the row's other values, since those are the
    /// requests the row is about, or every request when none does. Null when the file has no such column.
    /// </summary>
    private static HashSet<string>? StatusChecked(ApiDataRunFile data, IReadOnlyList<(ApiRequest Request, string Folder)> plan, ApiCollection collection, ApiEnvironment? environment)
    {
        var expected = data.ExpectedStatusIndex;
        if (expected < 0) return null;
        var columns = data.Columns.Where((_, index) => index != expected).ToHashSet(StringComparer.Ordinal);
        var users = plan.Where(entry => ApiDataRunUsage.NamesUsedBy(entry.Request, collection, environment).Any(columns.Contains)).Select(entry => entry.Request.Id).ToHashSet(StringComparer.Ordinal);
        return users.Count > 0 ? users : plan.Select(entry => entry.Request.Id).ToHashSet(StringComparer.Ordinal);
    }

    private static ApiFolder? Find(List<ApiFolder> folders, string id)
    {
        foreach (var folder in folders)
        {
            if (folder.Id == id) return folder;
            if (Find(folder.Folders, id) is { } found) return found;
        }
        return null;
    }
}
