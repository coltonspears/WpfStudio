using System.Net;
using System.Net.Sockets;
using WpfStudio.Api.Load;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Tests;

/// <summary>Requests that use what an earlier request captured: they are checked when they are sent, not before the run.</summary>
public sealed class ApiLoadCapturedAddressTests
{
    private static readonly ApiLoadPlan Twice = new() { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 2 };

    [Fact]
    public async Task ALaterRequestMayGoToAnAddressAnEarlierOneCaptured()
    {
        KeepAliveServer? server = null;
        await using var owned = server = new KeepAliveServer((line, _) => line.Contains("/start", StringComparison.Ordinal) ? (200, "{\"next\":\"" + server!.Address + "/page2\"}") : (200, "{}"));
        var collection = LoadTesting.Collection(server.Address,
            new ApiRequest { Name = "Start", Url = "{{baseUrl}}/start", Captures = [new ResponseCapture { Variable = "nextUrl", Expression = "$.next" }] },
            new ApiRequest { Name = "Next", Url = "{{nextUrl}}" });

        var result = await LoadTesting.Runner(collection, Twice).RunAsync(CancellationToken.None);

        Assert.Equal((4L, 0L), (result.Totals.Completed, result.Totals.Errors));
        Assert.Equal(2, server.Lines.Count(line => line.StartsWith("GET /page2 ", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ARequestThatUsesACaptureIsStillRefusedForWhatIsWrongOnItsOwn()
    {
        var handler = new FakeLoadHandler(TimeProvider.System, (_, _) => FakeLoadHandler.Ok("{\"next\":\"http://shop.test/2\"}"), TimeSpan.Zero);
        var collection = LoadTesting.Collection("http://shop.test",
            new ApiRequest { Name = "Start", Url = "{{baseUrl}}/start", Captures = [new ResponseCapture { Variable = "nextUrl", Expression = "$.next" }] },
            new ApiRequest { Name = "Next", Method = "NOT A METHOD", Url = "{{nextUrl}}" });

        var error = await Assert.ThrowsAsync<ApiRequestException>(() => LoadTesting.Runner(collection, Twice, handler: handler).RunAsync(CancellationToken.None));

        Assert.Equal("Next: 'NOT A METHOD' is not an HTTP method.", error.Message);
        Assert.Equal(0, handler.Count);
    }

    [Fact]
    public async Task AVariableOnlyALaterRequestCapturesIsStillMissing()
    {
        var handler = new FakeLoadHandler(TimeProvider.System, (_, _) => FakeLoadHandler.Ok("{\"next\":\"http://shop.test/2\"}"), TimeSpan.Zero);
        var collection = LoadTesting.Collection("http://shop.test",
            new ApiRequest { Name = "Next", Url = "{{nextUrl}}" },
            new ApiRequest { Name = "Start", Url = "{{baseUrl}}/start", Captures = [new ResponseCapture { Variable = "nextUrl", Expression = "$.next" }] });

        var error = await Assert.ThrowsAsync<ApiRequestException>(() => LoadTesting.Runner(collection, Twice, handler: handler).RunAsync(CancellationToken.None));

        Assert.StartsWith("Next: The address uses {{nextUrl}}", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, handler.Count);
    }

    [Fact]
    public async Task WhenTheCaptureFindsNothingTheLaterRequestFailsWithoutBeingSent()
    {
        var handler = new FakeLoadHandler(TimeProvider.System, (_, _) => FakeLoadHandler.Ok("{}"), TimeSpan.Zero);
        var collection = LoadTesting.Collection("http://shop.test",
            new ApiRequest { Name = "Start", Url = "{{baseUrl}}/start", Captures = [new ResponseCapture { Variable = "nextUrl", Expression = "$.next" }] },
            new ApiRequest { Name = "Next", Url = "{{nextUrl}}" });

        var result = await LoadTesting.Runner(collection, Twice, handler: handler).RunAsync(CancellationToken.None);

        Assert.Equal(2, handler.Count);
        Assert.Equal((4L, 2L), (result.Totals.Completed, result.Totals.Errors));
        Assert.Equal(2, result.Requests[1].Errors);
    }
}

/// <summary>Bodies over the 1 MB a load run keeps: tests that read the body cannot be judged on the start of it.</summary>
public sealed class ApiLoadLongBodyTests
{
    private const string Marker = "server-error-marker";
    private static readonly ApiLoadPlan Thrice = new() { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 3, ErrorRateLimit = 1 };
    private static readonly string Padding = new('x', ApiLoadRunnerOptions.MaxCheckedBodyBytes + 200_000);

    private static Task<ApiLoadSnapshot> RunAsync(string body, params ResponseTest[] tests)
    {
        var handler = new FakeLoadHandler(TimeProvider.System, (_, _) => FakeLoadHandler.Ok(body), TimeSpan.Zero);
        var collection = LoadTesting.Collection("http://shop.test", new ApiRequest { Name = "Report", Url = "{{baseUrl}}/report", Tests = [.. tests] });
        return LoadTesting.Runner(collection, Thrice, handler: handler).RunAsync(CancellationToken.None);
    }

    private static bool NamesNotChecked(ApiLoadSnapshot result) =>
        result.Totals.Failures.Any(count => count.Label.Contains("not checked", StringComparison.OrdinalIgnoreCase) && count.Count == 3);

    [Fact]
    public async Task ABodyThatDoesNotContainTestIsNotPassedOnTheStartOfALongBody()
    {
        var result = await RunAsync(Padding + Marker, new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.NotContains, Expected = Marker });

        Assert.True(NamesNotChecked(result), string.Join(", ", result.Totals.Failures));
        Assert.Contains("3 responses were not checked", result.Verdict.Text, StringComparison.Ordinal);
        Assert.Equal((3L, 0L, 3L, 3L), (result.Totals.Completed, result.Totals.Errors, result.Totals.Unchecked, result.Totals.Timed));
        // Nothing could be judged, so an error limit cannot be met; the response times are real and are kept.
        Assert.Equal("Failed: no response could be checked. 3 responses were not checked: their bodies are over 1 MB, more than a load run keeps", result.Verdict.Text);
    }

    [Fact]
    public void AnErrorLimitCannotPassWhenNoResponseCouldBeChecked()
    {
        var plan = new ApiLoadPlan { ErrorRateLimit = 1 };
        var none = new ApiLoadFigures { Completed = 1, Unchecked = 1, Timed = 1, Percentile95 = 10 };
        var some = new ApiLoadFigures { Completed = 4, Errors = 1, Unchecked = 2, Timed = 4, Percentile95 = 10 };

        Assert.Equal(new ApiLoadVerdict(false, "Failed: no response could be checked. 1 response was not checked: its body is over 1 MB, more than a load run keeps"), ApiLoadVerdict.Judge(plan, none));
        // The error rate is of the responses that could be judged: 1 of 2.
        Assert.Equal(50, some.ErrorRate);
        Assert.StartsWith("Failed: errors 50 % are over 1 %. 2 responses were not checked", ApiLoadVerdict.Judge(plan, some).Text, StringComparison.Ordinal);
        var passing = new ApiLoadFigures { Completed = 4, Unchecked = 2, Timed = 4, Percentile95 = 10 };
        Assert.Equal(new ApiLoadVerdict(true, "Passed. 2 responses were not checked: their bodies are over 1 MB, more than a load run keeps"), ApiLoadVerdict.Judge(plan, passing));
    }

    [Fact]
    public async Task AJsonTestIsNotFailedOnTheStartOfALongBody()
    {
        var result = await RunAsync("{\"pad\":\"" + Padding + "\",\"ok\":true}", new ResponseTest { Subject = TestSubject.JsonValue, Target = "$.ok", Operator = TestOperator.Equals, Expected = "true" });

        Assert.Equal(0, result.Totals.Errors);
        Assert.True(NamesNotChecked(result), string.Join(", ", result.Totals.Failures));
    }

    [Fact]
    public async Task ATestThatDoesNotReadTheBodyStillFailsALongResponse()
    {
        var result = await RunAsync(Padding,
            new ResponseTest { Subject = TestSubject.Status, Operator = TestOperator.Equals, Expected = "201" },
            new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.NotContains, Expected = Marker });

        Assert.Equal(3, result.Totals.Errors);
        Assert.Equal([new ApiLoadCount(ApiLoadFailures.Describe(ApiLoadFailure.CheckFailed), 3)], result.Totals.Failures);
    }

    [Fact]
    public async Task ABodyOfExactlyTheKeptSizeIsCheckedInFull()
    {
        var body = new string('x', ApiLoadRunnerOptions.MaxCheckedBodyBytes - Marker.Length) + Marker;

        var result = await RunAsync(body, new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.NotContains, Expected = Marker });

        Assert.Equal(3, result.Totals.Errors);
        Assert.Equal([new ApiLoadCount(ApiLoadFailures.Describe(ApiLoadFailure.CheckFailed), 3)], result.Totals.Failures);
    }
}

/// <summary>A run where no response arrived in full has no response times: it is not faster, and its times are not zero.</summary>
public sealed class ApiLoadUntimedRunTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ApiLoadUntimedRunTests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    /// <summary>One run for every test here, which only read it: Windows takes two seconds to refuse each of its three connections.</summary>
    private static readonly Lazy<Task<ApiLoadSnapshot>> Refused = new(RunRefusedAsync);

    private static async Task<ApiLoadSnapshot> RunRefusedAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var collection = LoadTesting.Collection("http://127.0.0.1:" + port, LoadTesting.Get("Closed", "/"));
        collection.Id = "c1";
        collection.Requests[0].Id = "r1";
        return await LoadTesting.Runner(collection, new ApiLoadPlan { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 3 }, requestId: "r1").RunAsync(CancellationToken.None);
    }

    /// <summary>A run of the same request and load where every response arrived in full.</summary>
    private static ApiLoadRecord Timed(ApiLoadSnapshot like, double p95) => ApiLoadRecord.From(new ApiLoadSnapshot
    {
        Plan = like.Plan, CollectionId = like.CollectionId, RequestId = like.RequestId, Target = like.Target, Elapsed = TimeSpan.FromSeconds(1),
        Totals = new ApiLoadFigures { Completed = 100, Timed = 100, Median = p95 / 2, Percentile95 = p95 },
        Verdict = new ApiLoadVerdict(null, ""), Finished = true,
    });

    [Fact]
    public async Task ARunWithNoResponseTimesIsNotCalledFaster()
    {
        var failed = await Refused.Value;
        Assert.Equal((3L, 0L), (failed.Totals.Completed, failed.Totals.Timed));

        var text = ApiLoadComparison.Describe(ApiLoadRecord.From(failed), Timed(failed, 400));

        Assert.DoesNotContain("faster", text, StringComparison.Ordinal);
        Assert.DoesNotContain("0.0 ms", text, StringComparison.Ordinal);
        Assert.Equal("No response arrived in full, so there are no response times to compare. Errors 100 %, up from 0 %.", text);
    }

    [Fact]
    public async Task ARunWithNoResponseTimesIsNotABaseline()
    {
        var failed = await Refused.Value;
        var history = new ApiLoadHistory(_root);
        await history.AddAsync(null, Timed(failed, 200), CancellationToken.None);
        await history.AddAsync(null, ApiLoadRecord.From(failed), CancellationToken.None);

        var previous = await history.AddAsync(null, Timed(failed, 240), CancellationToken.None);

        Assert.Equal(200, previous?.Percentile95);
        Assert.Equal("95th percentile 240 ms, 20 % slower than the last run.", ApiLoadComparison.Describe(Timed(failed, 240), previous));
    }

    [Fact]
    public async Task TheCsvLeavesTimesEmptyWhenNothingWasTimed()
    {
        var failed = await Refused.Value;

        var lines = ApiLoadExport.ToCsv(failed).Split("\r\n");

        Assert.StartsWith("All requests,,3,3,100,0,", lines[1], StringComparison.Ordinal);
        Assert.EndsWith(",,,,,,0,0,0", lines[1], StringComparison.Ordinal);
        var seconds = lines.SkipWhile(line => !line.StartsWith("Second,", StringComparison.Ordinal)).Skip(1).Where(line => line.Length > 0).ToList();
        Assert.NotEmpty(seconds);
        Assert.All(seconds, line => Assert.Matches(@"^\d+,\d+,\d+,$", line));
    }

    [Fact]
    public async Task TheMarkdownSummaryShowsNoTimesAndNoImprovement()
    {
        var failed = await Refused.Value;
        var comparison = ApiLoadComparison.Describe(ApiLoadRecord.From(failed), Timed(failed, 400));

        var markdown = ApiLoadExport.ToMarkdown(failed, comparison);

        Assert.Contains("| All requests | 3 |", markdown, StringComparison.Ordinal);
        Assert.Contains("| – | – | – | – | – |", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("faster", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHistoryWrittenBeforeTimedCountsStillLoadsAndCompares()
    {
        var history = new ApiLoadHistory(_root);
        Directory.CreateDirectory(_root);
        // As the first release wrote it: no count of timed responses (nor of responses not checked).
        var plan = new ApiLoadPlan().Normalized();
        var written = new[]
        {
            new ApiLoadRecord { Id = "a", CollectionId = "c1", RequestId = "r1", Plan = plan, Completed = 100, Median = 200, Percentile95 = 400 },
            new ApiLoadRecord { Id = "b", CollectionId = "c1", RequestId = "r1", Plan = plan, Completed = 100, Errors = 100 },
        };
        var old = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(written, ApiJson.Options))!.AsArray();
        foreach (var record in old) { record!.AsObject().Remove("timed"); record.AsObject().Remove("unchecked"); }
        Assert.DoesNotContain("timed", old.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        await File.WriteAllTextAsync(history.FileFor(null), old.ToJsonString());

        var loaded = await history.LoadAsync(null, CancellationToken.None);
        var current = new ApiLoadRecord { CollectionId = "c1", RequestId = "r1", Plan = plan, Completed = 100, Percentile95 = 300 };
        var previous = await history.AddAsync(null, current, CancellationToken.None);

        Assert.Equal(2, loaded.Count);
        Assert.Equal("a", previous?.Id);
        Assert.Equal("95th percentile 300 ms, 25 % faster than the last run.", ApiLoadComparison.Describe(current, previous));
    }
}
