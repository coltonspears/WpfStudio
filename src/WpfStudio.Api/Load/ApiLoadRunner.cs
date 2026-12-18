using System.Buffers;
using System.Net;
using System.Net.Security;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Testing;
using WpfStudio.Core.Net;

namespace WpfStudio.Api.Load;

/// <summary>The connection settings requests share a handler by.</summary>
public sealed record ApiLoadConnection(ProxyConfiguration Proxy, bool VerifyCertificates, bool FollowRedirects, bool UseCookies);

/// <summary>Where a load run sends through and what it times with.</summary>
public sealed class ApiLoadRunnerOptions
{
    /// <summary>Bodies are thrown away as they are read, except for this much when a request's tests or captures look at the body.</summary>
    public const int MaxCheckedBodyBytes = 1024 * 1024;

    public TimeProvider Time { get; init; } = TimeProvider.System;
    /// <summary>
    /// The proxy a request goes through: the API client's <see cref="ApiSender.ProxyFor"/>, so a load run uses what a
    /// normal send would. Without it, the request's or collection's own proxy, else the system's.
    /// </summary>
    public Func<ApiRequest, ApiCollection, EffectiveProxy>? ResolveProxy { get; init; }
    /// <summary>How long a request may take when it does not say (a timeout of 0 waits for ever in a normal send, never in a load run).</summary>
    public TimeSpan DefaultTimeout { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>For tests: makes the handler for a set of connection settings instead of a <see cref="SocketsHttpHandler"/>.</summary>
    internal Func<ApiLoadConnection, HttpMessageHandler>? CreateHandler { get; init; }
}

/// <summary>
/// Sends one request, or every request of a collection in order, from many virtual users at once, and measures how
/// the server holds up. Each user is a loop that builds the request exactly as a normal send does (variables,
/// sign-in, body), sends it, times it to the last byte of the response, waits the pause and goes again; the users
/// start evenly over the ramp-up. All users share one handler per set of connection settings, so connections are
/// pooled as a real client's would be, and one cookie jar of the run's own. Bodies are read and thrown away. The run
/// works on copies of the collection and environment: nothing the caller holds changes, and captures only flow from
/// one request to the next within a user. OAuth 2.0 tokens are not fetched or renewed: a request that needs a new
/// token stops the run from starting, so a rotating refresh token is never spent on a copy.
/// A runner runs once.
/// </summary>
public sealed class ApiLoadRunner
{
    public const string EveryRequest = "Every request in order";

    private readonly ApiCollection _collection;
    private readonly ApiEnvironment? _environment;
    private readonly ApiLoadRunnerOptions _options;
    private readonly TimeProvider _time;
    private readonly Step[] _steps;
    private readonly ApiLoadRecorder _recorder;
    private readonly string _target;
    private readonly string? _requestId;
    private int _state;
    private int _active;
    private long _start;
    private DateTimeOffset _startedAt;
    private ApiLoadSnapshot? _final;

    /// <param name="requestId">The request to send, or null for every request of the collection in the order the sidebar lists them.</param>
    /// <exception cref="ArgumentException">The collection has no such request, or no requests at all.</exception>
    public ApiLoadRunner(ApiCollection collection, string? requestId, ApiEnvironment? environment, ApiLoadPlan plan, ApiLoadRunnerOptions? options = null)
    {
        // Copied on the caller's thread before anything runs: the run then owns everything it reads.
        _collection = ApiJson.Clone(collection);
        _environment = environment is null ? null : ApiJson.Clone(environment);
        _options = options ?? new ApiLoadRunnerOptions();
        _time = _options.Time;
        Plan = plan.Normalized();
        var requests = Requests(_collection, requestId);
        if (requests.Count == 0) throw new ArgumentException(requestId is null ? "The collection has no requests to send." : "The request is not in the collection.", nameof(requestId));
        _requestId = requestId;
        _target = requestId is null ? EveryRequest : requests[0].Name;
        _steps = [.. requests.Select(entry => new Step(entry.Request, entry.Name, Timeout(entry.Request)))];
        _recorder = new ApiLoadRecorder([.. _steps.Select(step => (step.Request.Id, step.Name, step.Request.Method.Trim().ToUpperInvariant()))]);
    }

    public ApiLoadPlan Plan { get; }

    /// <summary>The requests a run sends, with their folder paths in their names: one, or all of them in sidebar order.</summary>
    public static IReadOnlyList<(ApiRequest Request, string Name)> Requests(ApiCollection collection, string? requestId) =>
        [.. CollectionRunner.Plan(collection, null).Where(entry => requestId is null || entry.Request.Id == requestId)
            .Select(entry => (entry.Request, entry.Folder.Length == 0 ? entry.Request.Name : entry.Folder + " / " + entry.Request.Name))];

    /// <summary>The numbers so far; after the run, its final numbers. Cheap enough to call twice a second.</summary>
    public ApiLoadSnapshot Snapshot()
    {
        if (Volatile.Read(ref _final) is { } final) return final;
        var started = Volatile.Read(ref _state) >= 2;
        var elapsed = started ? _time.GetElapsedTime(Interlocked.Read(ref _start)) : TimeSpan.Zero;
        // Only whole seconds go into the chart while it runs; the second under way would always look slow.
        return Make(elapsed, (int)Math.Floor(elapsed.TotalSeconds) - 1, finished: false, stopped: false);
    }

    /// <summary>Runs the plan to its end, or until <paramref name="cancellationToken"/> stops it, and returns the final numbers.</summary>
    /// <exception cref="ApiRequestException">A request cannot be sent as it stands; the message says what to change. Nothing was sent.</exception>
    public async Task<ApiLoadSnapshot> RunAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _state, 1, 0) != 0) throw new InvalidOperationException("A load run runs once.");
        var invokers = new Dictionary<ApiLoadConnection, HttpMessageInvoker>();
        try
        {
            var cookies = new CookieContainer();
            // What earlier requests capture has no value before the run; requests that use it are checked with stand-ins.
            var captured = new HashSet<string>(StringComparer.Ordinal);
            foreach (var step in _steps)
            {
                var connection = Check(step, captured);
                captured.UnionWith(step.Request.Captures.Where(capture => capture.Enabled).Select(capture => capture.Variable.Trim()).Where(name => name.Length > 0));
                if (!invokers.TryGetValue(connection, out var invoker)) invokers[connection] = invoker = new HttpMessageInvoker(CreateHandler(connection, cookies), disposeHandler: true);
                step.Invoker = invoker;
            }
            using var deadline = new CancellationTokenSource(Plan.Deadline, _time);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
            _startedAt = _time.GetLocalNow();
            Interlocked.Exchange(ref _start, _time.GetTimestamp());
            Volatile.Write(ref _state, 2);
            // Each user starts on the thread pool, so the caller's thread, often the UI's, sends nothing.
            var users = Enumerable.Range(0, Plan.VirtualUsers).Select(user => Task.Run(() => UserAsync(user, stop.Token), CancellationToken.None)).ToArray();
            await Task.WhenAll(users).ConfigureAwait(false);
            var elapsed = _time.GetElapsedTime(Interlocked.Read(ref _start));
            var stopped = cancellationToken.IsCancellationRequested || Plan.StopAfter == ApiLoadStopAfter.Iterations && deadline.IsCancellationRequested;
            var final = Make(elapsed, (int)Math.Ceiling(elapsed.TotalSeconds) - 1, finished: true, stopped);
            Volatile.Write(ref _final, final);
            return final;
        }
        finally
        {
            foreach (var invoker in invokers.Values) invoker.Dispose();
        }
    }

    private ApiLoadSnapshot Make(TimeSpan elapsed, int throughSecond, bool finished, bool stopped)
    {
        var (totals, rows, seconds) = _recorder.Read(elapsed, throughSecond);
        return new ApiLoadSnapshot
        {
            Plan = Plan, Collection = _collection.Name, CollectionId = _collection.Id, Target = _target, RequestId = _requestId,
            Environment = _environment?.Name ?? "", EnvironmentId = _environment?.Id ?? "",
            StartedAt = _startedAt, Elapsed = elapsed, ActiveUsers = Volatile.Read(ref _active),
            Totals = totals, Requests = rows, Seconds = seconds, Finished = finished, Stopped = stopped,
            Verdict = ApiLoadVerdict.Judge(Plan, totals),
        };
    }

    private TimeSpan Timeout(ApiRequest request) => request.Settings.TimeoutSeconds > 0 ? TimeSpan.FromSeconds(request.Settings.TimeoutSeconds) : _options.DefaultTimeout;

    /// <summary>
    /// What would stop a request on every send, found before anything is sent: a proxy that is not valid, an OAuth 2.0
    /// token that is missing or out of date, an address or body that cannot be built. A variable that an earlier request
    /// captures (<paramref name="captured"/>) and nothing else defines gets its value only during the run, as in the
    /// collection runner: the request is built with stand-ins for it instead, a whole address and then a plain value,
    /// so what is wrong with the request on its own is still found, and what depends on the capture is found when it is sent.
    /// </summary>
    private ApiLoadConnection Check(Step step, IReadOnlySet<string> captured)
    {
        var request = step.Request;
        var proxy = _options.ResolveProxy?.Invoke(request, _collection) ?? ProxyResolution.Resolve(ProxyConfiguration.SystemDefault, _collection.Proxy, request.Proxy);
        if (proxy.Configuration.Validate() is { } proxyError) throw new ApiRequestException($"{step.Name}: {proxyError} ({proxy.Source})");
        var auth = ApiRequestBuilder.EffectiveAuth(request, _collection);
        var typedAuthorization = request.Headers.Exists(header => header.Enabled && header.Key.Trim().Equals("Authorization", StringComparison.OrdinalIgnoreCase));
        if (auth.Kind == AuthKind.OAuth2 && !typedAuthorization && (auth.OAuth?.Token is not { AccessToken.Length: > 0 } token || OAuthClient.IsExpired(token, _time.GetUtcNow())))
            throw new ApiRequestException($"{step.Name} signs in with OAuth 2.0 and has no current token. Send it once in the API client to get a new one, then start the load run.");
        var known = NewResolver(Variables(_collection.Variables), Variables(_environment?.Variables));
        var pending = captured.Where(name => !known.TryGet(name, out _)).ToList();
        Exception? problem = null;
        string?[] standIns = pending.Count == 0 ? [null] : CaptureStandIns;
        foreach (var standIn in standIns)
        {
            var variables = Variables(_collection.Variables);
            if (standIn is not null) variables.AddRange(pending.Select(name => new KeyValue(name, standIn)));
            try
            {
                using var probe = ApiRequestBuilder.Build(request, _collection, NewResolver(variables, Variables(_environment?.Variables)));
                problem = null;
                break;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ApiRequestException) { problem ??= exception; }
        }
        if (problem is not null) throw new ApiRequestException($"{step.Name}: {problem.Message}", problem);
        return new ApiLoadConnection(proxy.Configuration, request.Settings.VerifyCertificates, request.Settings.FollowRedirects, request.Settings.UseCookies);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5359", Justification = "Only for a request whose sender turned certificate verification off, which is on by default, to reach a development server with a self-signed certificate; as a normal send does.")]
    private HttpMessageHandler CreateHandler(ApiLoadConnection connection, CookieContainer cookies)
    {
        if (_options.CreateHandler is { } create) return create(connection);
        // The same settings as a normal send's handler, so the load is what the client would send.
        var handler = new SocketsHttpHandler
        {
            Proxy = connection.Proxy.CreateProxy(),
            UseProxy = true,
            AllowAutoRedirect = connection.FollowRedirects,
            MaxAutomaticRedirections = 10,
            UseCookies = connection.UseCookies,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(30),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        if (connection.UseCookies) handler.CookieContainer = cookies;
        if (!connection.VerifyCertificates) handler.SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = static (_, _, _, _) => true };
        return handler;
    }

    private async Task UserAsync(int user, CancellationToken stop)
    {
        try
        {
            var offset = ApiLoadPlan.StartOffset(user, Plan.VirtualUsers, Plan.RampUp);
            if (offset > TimeSpan.Zero) await Task.Delay(offset, _time, stop).ConfigureAwait(false);
            stop.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _active);
            try
            {
                // Each user keeps its own variables, so what one request captures reaches the next request of the same user only.
                var variables = new UserVariables(this);
                var first = true;
                for (var pass = 0; Plan.StopAfter == ApiLoadStopAfter.Time || pass < Plan.Iterations; pass++)
                {
                    for (var index = 0; index < _steps.Length; index++)
                    {
                        stop.ThrowIfCancellationRequested();
                        if (!first && Plan.Pause > TimeSpan.Zero) await Task.Delay(Plan.Pause, _time, stop).ConfigureAwait(false);
                        first = false;
                        await SendAsync(index, variables, stop).ConfigureAwait(false);
                    }
                }
            }
            finally { Interlocked.Decrement(ref _active); }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }

    private async Task SendAsync(int index, UserVariables variables, CancellationToken stop)
    {
        var step = _steps[index];
        PreparedRequest prepared;
        try { prepared = ApiRequestBuilder.Build(step.Request, _collection, variables.Resolver); }
        catch (Exception exception) when (exception is ApiRequestException or IOException or UnauthorizedAccessException)
        {
            // Such as a body file deleted during the run. Nothing went out; yield so a user that fails at once does not hold a thread.
            Record(index, null, ApiLoadFailure.Other, null, 0);
            await Task.Yield();
            return;
        }
        using (prepared)
        using (var timeout = new CancellationTokenSource(step.Timeout, _time))
        using (var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, timeout.Token))
        {
            var started = _time.GetTimestamp();
            int? status = null;
            long bytes = 0;
            try
            {
                using var response = await step.Invoker!.SendAsync(prepared.Message, linked.Token).ConfigureAwait(false);
                status = (int)response.StatusCode;
                byte[]? body;
                (bytes, body) = await DrainAsync(response.Content, step.NeedsBody, linked.Token).ConfigureAwait(false);
                var milliseconds = _time.GetElapsedTime(started).TotalMilliseconds;
                Record(index, status, Judge(step, response, body, bytes, milliseconds, variables), milliseconds, bytes);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { Record(index, status, ApiLoadFailure.Cancelled, null, bytes); }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { Record(index, status, ApiLoadFailure.TimedOut, null, bytes); }
            catch (Exception exception) when (exception is HttpRequestException or IOException or System.Security.Authentication.AuthenticationException or System.Net.Sockets.SocketException or InvalidOperationException or NotSupportedException)
            {
                Record(index, status, ApiLoadFailures.Classify(exception), null, bytes);
            }
        }
    }

    private void Record(int index, int? status, ApiLoadFailure failure, double? milliseconds, long bytes) =>
        _recorder.Record(index, _time.GetElapsedTime(Interlocked.Read(ref _start)), status, failure, milliseconds, bytes);

    /// <summary>Reads the body to its end and throws it away, keeping the start of it only when a test or capture needs it.</summary>
    internal static async Task<(long Bytes, byte[]? Body)> DrainAsync(HttpContent content, bool keep, CancellationToken cancellationToken)
    {
        var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
            try
            {
                using var kept = keep ? new MemoryStream() : null;
                long total = 0;
                int read;
                while ((read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (kept is not null && kept.Length < ApiLoadRunnerOptions.MaxCheckedBodyBytes)
                        kept.Write(buffer, 0, (int)Math.Min(read, ApiLoadRunnerOptions.MaxCheckedBodyBytes - kept.Length));
                }
                return (total, kept?.ToArray());
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        }
    }

    /// <summary>
    /// Whether a response counts as a failure. A request with tests of its own is judged by them, as the collection runner
    /// does, so a test that expects 404 passes on 404; without tests, 400 and above fail. Captures go into the user's variables.
    /// When the body is longer than a run keeps, the tests that read it are not run on the start of it, which could pass
    /// a "does not contain" or fail a JSON test wrongly: the other tests still decide a failure, and if they pass, the
    /// response is counted as not checked.
    /// </summary>
    private static ApiLoadFailure Judge(Step step, HttpResponseMessage response, byte[]? body, long bytes, double milliseconds, UserVariables variables)
    {
        var status = (int)response.StatusCode;
        if (!step.HasChecks) return ApiLoadFailures.IsErrorStatus(status) ? ApiLoadFailure.HttpStatus : ApiLoadFailure.None;
        var kept = body ?? [];
        var truncated = body is not null && bytes > body.Length;
        var contentType = response.Content.Headers.ContentType;
        var text = ApiSender.Decode(kept, contentType);
        var mediaType = contentType?.MediaType;
        var checkable = new ApiResponse
        {
            StatusCode = status,
            ReasonPhrase = response.ReasonPhrase ?? response.StatusCode.ToString(),
            HttpVersion = "HTTP/" + response.Version,
            Headers = [.. response.Headers.Concat(response.Content.Headers).SelectMany(header => header.Value.Select(value => new KeyValue(header.Key, value)))],
            Body = kept,
            Truncated = truncated,
            ElapsedMilliseconds = (long)milliseconds,
            MediaType = mediaType,
            Text = text,
            Pretty = text,
            IsJson = mediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true,
        };
        var unjudged = truncated && step.BodyTests;
        var outcome = ResponseChecks.Evaluate(unjudged ? step.WithoutBodyTests : step.Request, checkable, variables.Resolver);
        if (outcome.Captures.Count > 0)
        {
            ResponseChecks.Apply(outcome.Captures, variables.Target, out var changed);
            if (changed) variables.Refresh();
        }
        if (!outcome.AllPassed) return ApiLoadFailure.CheckFailed;
        if (unjudged) return ApiLoadFailure.NotChecked;
        if (outcome.Tests.Count > 0) return ApiLoadFailure.None;
        return ApiLoadFailures.IsErrorStatus(status) ? ApiLoadFailure.HttpStatus : ApiLoadFailure.None;
    }

    /// <summary>What a captured variable stands for while a request is checked before the run: a whole address, else a plain value such as an id.</summary>
    private static readonly string?[] CaptureStandIns = ["http://captured.invalid/", "1"];

    private VariableResolver NewResolver(List<KeyValue> collection, List<KeyValue>? environment) => new(collection, environment, _time);

    private static List<KeyValue> Variables(List<KeyValue>? source) => source is null ? [] : [.. source.Select(ApiJson.Clone)];

    /// <summary>One request of the plan and what sending it needs.</summary>
    private sealed class Step(ApiRequest request, string name, TimeSpan timeout)
    {
        public ApiRequest Request { get; } = request;
        public string Name { get; } = name;
        public TimeSpan Timeout { get; } = timeout;
        public HttpMessageInvoker? Invoker { get; set; }
        public bool HasChecks { get; } = request.Tests.Exists(test => test.Enabled) || request.Captures.Exists(capture => capture.Enabled && capture.Variable.Trim().Length > 0);
        /// <summary>Tests that read the body; the others look at the status, the time and the headers only.</summary>
        public bool BodyTests { get; } = request.Tests.Exists(ReadsBody);
        /// <summary>The request with only the tests that do not read the body, for a response whose body was too long to keep whole.</summary>
        public ApiRequest WithoutBodyTests => field ??= WithoutBody(Request);
        /// <summary>Tests or captures that read the body.</summary>
        public bool NeedsBody { get; } = request.Tests.Exists(ReadsBody)
            || request.Captures.Exists(capture => capture.Enabled && capture.Source is CaptureSource.JsonValue or CaptureSource.Regex or CaptureSource.Body);

        private static bool ReadsBody(ResponseTest test) => test.Enabled && test.Subject is TestSubject.Body or TestSubject.JsonValue;

        private static ApiRequest WithoutBody(ApiRequest request)
        {
            var copy = ApiJson.Clone(request);
            copy.Tests.RemoveAll(ReadsBody);
            return copy;
        }
    }

    /// <summary>A user's own copy of the variables, which captures write into, as the collection runner's run does.</summary>
    private sealed class UserVariables
    {
        private readonly ApiLoadRunner _runner;
        private readonly List<KeyValue> _collection;
        private readonly List<KeyValue>? _environment;

        public UserVariables(ApiLoadRunner runner)
        {
            _runner = runner;
            _collection = Variables(runner._collection.Variables);
            _environment = runner._environment is null ? null : Variables(runner._environment.Variables);
            Resolver = runner.NewResolver(_collection, _environment);
        }

        public VariableResolver Resolver { get; private set; }
        /// <summary>Where captures go: the environment's variables when there is one, else the collection's.</summary>
        public List<KeyValue> Target => _environment ?? _collection;
        public void Refresh() => Resolver = _runner.NewResolver(_collection, _environment);
    }
}
