using System.Net;
using System.Net.Sockets;
using System.Text;
using WpfStudio.Api.Load;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Core.Net;

namespace WpfStudio.Api.Tests;

/// <summary>Runs on the test's own clock and a handler with no network: time, ramp-up, pause, limits and cancellation.</summary>
public sealed class ApiLoadRunnerClockTests
{
    private static readonly TimeSpan Tenth = TimeSpan.FromMilliseconds(100);

    private static ApiCollection Shop() => LoadTesting.Collection("http://shop.test", LoadTesting.Get("Ping", "/ping"));

    [Fact]
    public async Task ATimedRunStopsAtItsTimeAndCutsOffTheRequestInFlight()
    {
        var time = new ManualTime();
        var handler = new FakeLoadHandler(time, (_, _) => FakeLoadHandler.Ok(), Tenth);
        var runner = LoadTesting.Runner(Shop(), new ApiLoadPlan { VirtualUsers = 1, Duration = TimeSpan.FromSeconds(1) }, time, handler);

        // The user waits on its response; in the last step the run's end is due at the same moment.
        var result = await LoadTesting.DriveAsync(time, runner.RunAsync(CancellationToken.None), Tenth, () => time.CountDueIn(Tenth) == (time.Now + Tenth == TimeSpan.FromSeconds(1) ? 2 : 1));

        Assert.True(result.Finished);
        Assert.False(result.Stopped);
        Assert.Equal(TimeSpan.FromSeconds(1), result.Elapsed);
        Assert.Equal((9L, 0L, 1L), (result.Totals.Completed, result.Totals.Errors, result.Totals.Cancelled));
        Assert.Equal(9, result.Totals.RequestsPerSecond, 6);
        Assert.Equal(100, result.Totals.Median);
        Assert.Equal(100, result.Totals.Percentile99);
        Assert.Equal(0, result.Totals.ErrorRate);
        Assert.Equal([new ApiLoadCount("200", 9)], result.Totals.StatusCodes);
    }

    [Fact]
    public async Task LiveNumbersShowWholeSecondsOnly()
    {
        var time = new ManualTime();
        var handler = new FakeLoadHandler(time, (_, _) => FakeLoadHandler.Ok(), Tenth);
        var runner = LoadTesting.Runner(Shop(), new ApiLoadPlan { VirtualUsers = 2, Duration = TimeSpan.FromSeconds(10) }, time, handler);
        using var stop = new CancellationTokenSource();
        var run = runner.RunAsync(stop.Token);

        for (var step = 0; step < 20; step++)
        {
            await LoadTesting.Eventually(() => time.CountDueIn(Tenth) == 2, "both users to wait for a response");
            time.Advance(Tenth);
        }
        await LoadTesting.Eventually(() => time.CountDueIn(Tenth) == 2, "both users to wait for a response");
        var live = runner.Snapshot();

        Assert.False(live.Finished);
        Assert.Equal(2, live.ActiveUsers);
        Assert.Equal(TimeSpan.FromSeconds(2), live.Elapsed);
        Assert.Equal(40, live.Totals.Completed);
        Assert.Equal([new ApiLoadSecond(1, 18, 0, 100, 18), new ApiLoadSecond(2, 20, 0, 100, 20)], live.Seconds);

        stop.Cancel();
        var final = await run;
        Assert.True(final.Stopped);
        Assert.Equal(2, final.Totals.Cancelled);
    }

    [Fact]
    public async Task UsersStartEvenlyOverTheRampUp()
    {
        var time = new ManualTime();
        var handler = new FakeLoadHandler(time, (_, _) => FakeLoadHandler.Ok(), TimeSpan.Zero);
        var runner = LoadTesting.Runner(Shop(), new ApiLoadPlan { VirtualUsers = 4, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 1, RampUp = TimeSpan.FromSeconds(2) }, time, handler);
        var half = TimeSpan.FromMilliseconds(500);

        var result = await LoadTesting.DriveAsync(time, runner.RunAsync(CancellationToken.None), half, () =>
        {
            var expected = Math.Min(4, 1 + (int)(time.Now / half));
            var snapshot = runner.Snapshot();
            return handler.Count == expected && snapshot.Totals.Completed == expected && snapshot.ActiveUsers == 0;
        });

        Assert.Equal([0.0, 0.5, 1.0, 1.5], handler.Arrivals.Select(arrival => arrival.At.TotalSeconds).Order());
        Assert.Equal(4, result.Totals.Completed);
    }

    [Fact]
    public async Task EachUserWaitsThePauseBetweenRequests()
    {
        var time = new ManualTime();
        var handler = new FakeLoadHandler(time, (_, _) => FakeLoadHandler.Ok(), TimeSpan.Zero);
        var second = TimeSpan.FromSeconds(1);
        var runner = LoadTesting.Runner(Shop(), new ApiLoadPlan { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 3, Pause = second }, time, handler);

        var result = await LoadTesting.DriveAsync(time, runner.RunAsync(CancellationToken.None), second, () => time.CountDueIn(second) == 1);

        Assert.Equal([0.0, 1, 2], handler.Arrivals.Select(arrival => arrival.At.TotalSeconds));
        Assert.Equal(3, result.Totals.Completed);
        Assert.False(result.Stopped);
    }

    [Fact]
    public async Task IterationsStopEachUserAfterItsPasses()
    {
        var time = new ManualTime();
        var handler = new FakeLoadHandler(time, (_, _) => FakeLoadHandler.Ok(), Tenth);
        var collection = LoadTesting.Collection("http://shop.test", LoadTesting.Get("Ping", "/ping"), LoadTesting.Get("Pets", "/pets"));
        var runner = LoadTesting.Runner(collection, new ApiLoadPlan { VirtualUsers = 3, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 4 }, time, handler);

        var result = await LoadTesting.DriveAsync(time, runner.RunAsync(CancellationToken.None), Tenth, () => time.CountDueIn(Tenth) == 3);

        Assert.Equal(24, handler.Count);
        Assert.Equal(24, result.Totals.Completed);
        Assert.Equal([12L, 12L], result.Requests.Select(row => row.Completed));
        Assert.Equal(TimeSpan.FromMilliseconds(800), result.Elapsed);
        Assert.False(result.Stopped);
    }

    [Fact]
    public async Task IterationsCannotOutlastTheTenMinuteLimit()
    {
        var time = new ManualTime();
        var minute = TimeSpan.FromMinutes(1);
        var handler = new FakeLoadHandler(time, (_, _) => FakeLoadHandler.Ok(), minute);
        var request = LoadTesting.Get("Slow", "/slow");
        request.Settings.TimeoutSeconds = 3600;
        var runner = LoadTesting.Runner(LoadTesting.Collection("http://shop.test", request), new ApiLoadPlan { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 1_000_000 }, time, handler);

        var result = await LoadTesting.DriveAsync(time, runner.RunAsync(CancellationToken.None), minute, () => time.CountDueIn(minute) == (time.Now + minute == TimeSpan.FromMinutes(10) ? 2 : 1));

        Assert.Equal(ApiLoadPlan.MaxIterations, runner.Plan.Iterations);
        Assert.Equal(TimeSpan.FromMinutes(10), result.Elapsed);
        Assert.True(result.Stopped);
        Assert.Equal((9L, 1L), (result.Totals.Completed, result.Totals.Cancelled));
    }

    [Fact]
    public async Task NoMoreThanTwoHundredUsersRun()
    {
        var handler = new FakeLoadHandler(TimeProvider.System, (_, _) => FakeLoadHandler.Ok(), TimeSpan.Zero);
        var runner = LoadTesting.Runner(Shop(), new ApiLoadPlan { VirtualUsers = 5000, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 1 }, handler: handler);

        var result = await runner.RunAsync(CancellationToken.None);

        Assert.Equal(200, runner.Plan.VirtualUsers);
        Assert.Equal(200, handler.Count);
        Assert.Equal(200, result.Totals.Completed);
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(5, 5)]
    public async Task ARequestWithNoAnswerTimesOutAfterItsOwnTimeoutOrThirtySeconds(int timeoutSeconds, int expectedSeconds)
    {
        var time = new ManualTime();
        var handler = new FakeLoadHandler(time, (_, _) => FakeLoadHandler.Ok(), TimeSpan.Zero) { Hang = true };
        var request = LoadTesting.Get("Hangs", "/hang");
        request.Settings.TimeoutSeconds = timeoutSeconds;
        var timeout = TimeSpan.FromSeconds(expectedSeconds);
        var runner = LoadTesting.Runner(LoadTesting.Collection("http://shop.test", request), new ApiLoadPlan { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 2 }, time, handler);

        var result = await LoadTesting.DriveAsync(time, runner.RunAsync(CancellationToken.None), timeout, () => time.CountDueIn(timeout) == 1);

        Assert.Equal((2L, 2L, 0L), (result.Totals.Completed, result.Totals.Errors, result.Totals.Timed));
        Assert.Equal([new ApiLoadCount(ApiLoadFailures.Describe(ApiLoadFailure.TimedOut), 2)], result.Totals.Failures);
        Assert.Equal(TimeSpan.FromSeconds(2 * expectedSeconds), result.Elapsed);
    }

    [Fact]
    public async Task StoppingEndsTheRunAtOnceWithoutWaitingForResponses()
    {
        var time = new ManualTime();
        var handler = new FakeLoadHandler(time, (_, _) => FakeLoadHandler.Ok(), TimeSpan.FromSeconds(20));
        var runner = LoadTesting.Runner(Shop(), new ApiLoadPlan { VirtualUsers = 3, Duration = TimeSpan.FromMinutes(5) }, time, handler);
        using var stop = new CancellationTokenSource();
        var run = runner.RunAsync(stop.Token);
        await LoadTesting.Eventually(() => time.CountDueIn(TimeSpan.FromSeconds(20)) == 3, "every user to send");

        await stop.CancelAsync();
        var result = await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(result.Finished);
        Assert.True(result.Stopped);
        Assert.Equal((0L, 3L), (result.Totals.Completed, result.Totals.Cancelled));
        Assert.Equal(TimeSpan.Zero, result.Elapsed);
        Assert.Equal(0, result.ActiveUsers);
    }

    [Fact]
    public async Task ALimitedRunGetsItsVerdict()
    {
        var time = new ManualTime();
        var handler = new FakeLoadHandler(time, (_, number) => FakeLoadHandler.Ok(status: number % 10 == 0 ? HttpStatusCode.InternalServerError : HttpStatusCode.OK), Tenth);
        var plan = new ApiLoadPlan { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 20, Percentile95Limit = TimeSpan.FromMilliseconds(250), ErrorRateLimit = 5 };
        var runner = LoadTesting.Runner(Shop(), plan, time, handler);

        var result = await LoadTesting.DriveAsync(time, runner.RunAsync(CancellationToken.None), Tenth, () => time.CountDueIn(Tenth) == 1);

        Assert.Equal((20L, 2L), (result.Totals.Completed, result.Totals.Errors));
        Assert.Equal(new ApiLoadVerdict(false, "Failed: errors 10 % are over 5 %"), result.Verdict);
        Assert.Equal([new ApiLoadCount("200", 18), new ApiLoadCount("500", 2)], result.Totals.StatusCodes);
    }

    [Fact]
    public void ASnapshotBeforeTheStartIsEmpty()
    {
        var runner = LoadTesting.Runner(Shop(), new ApiLoadPlan(), new ManualTime(), new FakeLoadHandler(TimeProvider.System, (_, _) => FakeLoadHandler.Ok(), TimeSpan.Zero));
        var snapshot = runner.Snapshot();
        Assert.False(snapshot.Finished);
        Assert.Equal(0, snapshot.Totals.Completed);
        Assert.Empty(snapshot.Seconds);
        Assert.Equal("Shop · Every request in order", snapshot.Title);
    }
}

/// <summary>Runs against servers on the loopback interface that the tests start themselves.</summary>
public sealed class ApiLoadRunnerNetworkTests
{
    [Fact]
    public async Task UsersShareConnectionsAsARealClientWould()
    {
        await using var server = new KeepAliveServer((_, _) => (200, """{"ok":true}"""));
        var runner = LoadTesting.Runner(LoadTesting.Collection(server.Address, LoadTesting.Get("Ping", "/ping")), new ApiLoadPlan { VirtualUsers = 4, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 25 });

        var result = await runner.RunAsync(CancellationToken.None);

        Assert.Equal(100, server.Requests);
        Assert.InRange(server.Connections, 1, 4);
        Assert.Equal((100L, 0L, 100L), (result.Totals.Completed, result.Totals.Errors, result.Totals.Timed));
        Assert.Equal(100 * 11, result.Totals.Bytes);
        Assert.True(result.Totals.Median > 0);
        Assert.True(result.Totals.Slowest >= result.Totals.Percentile99);
    }

    [Fact]
    public async Task EveryRequestInOrderGetsARowEach()
    {
        await using var server = new KeepAliveServer((_, _) => (200, "{}"));
        var collection = LoadTesting.Collection(server.Address, LoadTesting.Get("Ping", "/ping"));
        collection.Folders.Add(new ApiFolder { Name = "Account", Requests = [new ApiRequest { Name = "Log in", Method = "POST", Url = "{{baseUrl}}/login", BodyMode = BodyMode.Json, Body = """{"user":"ann"}""" }] });
        var runner = LoadTesting.Runner(collection, new ApiLoadPlan { VirtualUsers = 3, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 5 });

        var result = await runner.RunAsync(CancellationToken.None);

        Assert.Equal(ApiLoadRunner.EveryRequest, result.Target);
        Assert.Null(result.RequestId);
        Assert.Equal(["Account / Log in", "Ping"], result.Requests.Select(row => row.Name));
        Assert.Equal(["POST", "GET"], result.Requests.Select(row => row.Method));
        Assert.Equal([15L, 15L], result.Requests.Select(row => row.Completed));
        Assert.Equal(30, result.Totals.Completed);
        Assert.Equal(15, server.Lines.Count(line => line.StartsWith("POST /login ", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task OneRequestOfACollectionRunsAlone()
    {
        await using var server = new KeepAliveServer((_, _) => (200, "{}"));
        var ping = LoadTesting.Get("Ping", "/ping");
        var collection = LoadTesting.Collection(server.Address, ping, LoadTesting.Get("Pets", "/pets"));
        var runner = LoadTesting.Runner(collection, new ApiLoadPlan { VirtualUsers = 2, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 3 }, requestId: ping.Id);

        var result = await runner.RunAsync(CancellationToken.None);

        Assert.Equal(("Ping", ping.Id), (result.Target, result.RequestId));
        Assert.Empty(result.Requests);
        Assert.All(server.Lines, line => Assert.StartsWith("GET /ping ", line));
        Assert.Equal(6, server.Requests);
    }

    [Fact]
    public async Task StatusCodesAreCountedAndErrorStatusesFail()
    {
        await using var server = new KeepAliveServer((_, number) => (number % 2 == 0 ? 503 : 200, "{}"));
        var runner = LoadTesting.Runner(LoadTesting.Collection(server.Address, LoadTesting.Get("Flaky", "/flaky")), new ApiLoadPlan { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 10 });

        var result = await runner.RunAsync(CancellationToken.None);

        Assert.Equal([new ApiLoadCount("200", 5), new ApiLoadCount("503", 5)], result.Totals.StatusCodes);
        Assert.Equal([new ApiLoadCount(ApiLoadFailures.Describe(ApiLoadFailure.HttpStatus), 5)], result.Totals.Failures);
        Assert.Equal(50, result.Totals.ErrorRate);
        Assert.Equal(10, result.Totals.Timed);
    }

    [Fact]
    public async Task ARequestsOwnTestsDecideWhatCountsAsAFailure()
    {
        await using var server = new KeepAliveServer((line, _) => line.Contains("/missing", StringComparison.Ordinal) ? (404, "{}") : (200, """{"count":3}"""));
        var expectsMissing = LoadTesting.Get("Missing", "/missing");
        expectsMissing.Tests.Add(new ResponseTest { Subject = TestSubject.Status, Expected = "404" });
        var countIsFour = LoadTesting.Get("Count", "/count");
        countIsFour.Tests.Add(new ResponseTest { Subject = TestSubject.JsonValue, Target = "$.count", Expected = "4" });
        var runner = LoadTesting.Runner(LoadTesting.Collection(server.Address, expectsMissing, countIsFour), new ApiLoadPlan { VirtualUsers = 2, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 3 });

        var result = await runner.RunAsync(CancellationToken.None);

        Assert.Equal([0L, 6L], result.Requests.Select(row => row.Errors));
        Assert.Equal([new ApiLoadCount(ApiLoadFailures.Describe(ApiLoadFailure.CheckFailed), 6)], result.Totals.Failures);
    }

    [Fact]
    public async Task CapturesFlowToTheNextRequestOfTheSameUser()
    {
        var issued = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        await using var server = new KeepAliveServer((line, number) =>
        {
            if (!line.Contains("/login", StringComparison.Ordinal)) return (200, "{}");
            var value = "v" + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            issued[value] = true;
            return (200, "{\"session\":\"" + value + "\"}");
        });
        var collection = LoadTesting.Collection(server.Address);
        collection.Auth = new ApiAuth { Kind = AuthKind.Bearer, Token = "{{session}}" };
        collection.Folders.Add(new ApiFolder
        {
            Name = "Flow",
            Requests =
            [
                new ApiRequest { Name = "Log in", Method = "POST", Url = "{{baseUrl}}/login", Auth = new ApiAuth { Kind = AuthKind.None }, Captures = [new ResponseCapture { Variable = "session", Expression = "$.session" }] },
                new ApiRequest { Name = "Me", Url = "{{baseUrl}}/me" },
            ],
        });
        var runner = LoadTesting.Runner(collection, new ApiLoadPlan { VirtualUsers = 2, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 3 });

        var result = await runner.RunAsync(CancellationToken.None);

        Assert.Equal(0, result.Totals.Errors);
        Assert.Equal(6, server.Authorizations.Count);
        Assert.All(server.Authorizations, header => Assert.True(issued.ContainsKey(header["Bearer ".Length..]), header));
        // The run works on a copy: the caller's collection gains no variable.
        Assert.DoesNotContain(collection.Variables, variable => variable.Key == "session");
    }

    [Fact]
    public async Task ARefusedConnectionIsAConnectionFailure()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var runner = LoadTesting.Runner(LoadTesting.Collection("http://127.0.0.1:" + port, LoadTesting.Get("Closed", "/")), new ApiLoadPlan { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 3 });

        var result = await runner.RunAsync(CancellationToken.None);

        Assert.Equal((3L, 3L, 0L), (result.Totals.Completed, result.Totals.Errors, result.Totals.Timed));
        Assert.Equal([new ApiLoadCount(ApiLoadFailures.Describe(ApiLoadFailure.Connection), 3)], result.Totals.Failures);
    }

    [Fact]
    public async Task AResetConnectionIsAConnectionFailure()
    {
        await using var server = new MisbehavingServer(MisbehavingServer.Behaviour.ResetAfterRequest);
        var runner = LoadTesting.Runner(LoadTesting.Collection("http://127.0.0.1:" + server.Port, LoadTesting.Get("Resets", "/")), new ApiLoadPlan { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 3 });

        var result = await runner.RunAsync(CancellationToken.None);

        Assert.Equal((3L, 3L), (result.Totals.Completed, result.Totals.Errors));
        Assert.Equal([new ApiLoadCount(ApiLoadFailures.Describe(ApiLoadFailure.Connection), 3)], result.Totals.Failures);
        Assert.True(server.Accepted >= 3);
    }

    [Fact]
    public async Task AServerThatDoesNotSpeakTlsIsATlsFailure()
    {
        await using var server = new MisbehavingServer(MisbehavingServer.Behaviour.PlainTextReply);
        var runner = LoadTesting.Runner(LoadTesting.Collection("https://127.0.0.1:" + server.Port, LoadTesting.Get("Secure", "/")), new ApiLoadPlan { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 2 });

        var result = await runner.RunAsync(CancellationToken.None);

        Assert.Equal([new ApiLoadCount(ApiLoadFailures.Describe(ApiLoadFailure.Tls), 2)], result.Totals.Failures);
    }

    [Fact]
    public async Task ASilentServerTimesOutOnTheRunsClock()
    {
        await using var server = new MisbehavingServer(MisbehavingServer.Behaviour.Hang);
        var time = new ManualTime();
        // A request's own timeout, 100 seconds unless it says otherwise, runs on the run's clock.
        var timeout = TimeSpan.FromSeconds(new RequestSettings().TimeoutSeconds);
        var runner = LoadTesting.Runner(LoadTesting.Collection("http://127.0.0.1:" + server.Port, LoadTesting.Get("Silent", "/")),
            new ApiLoadPlan { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 1 }, time);

        var run = runner.RunAsync(CancellationToken.None);
        await LoadTesting.Eventually(() => server.Accepted == 1 && time.CountDueIn(timeout) == 1, "the request to reach the server");
        time.Advance(timeout);
        var result = await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal([new ApiLoadCount(ApiLoadFailures.Describe(ApiLoadFailure.TimedOut), 1)], result.Totals.Failures);
    }

    [Fact]
    public async Task ItSendsThroughTheProxyANormalSendWouldUse()
    {
        await using var proxy = new TestServer((_, _) => TestServer.Response(200, "OK", "{}"));
        var collection = LoadTesting.Collection("http://api.example.test", LoadTesting.Get("Pets", "/pets"));
        var runner = new ApiLoadRunner(collection, null, null, new ApiLoadPlan { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 2 }, new ApiLoadRunnerOptions
        {
            ResolveProxy = (_, _) => new EffectiveProxy(new ProxyConfiguration(ProxyMode.Manual, proxy.Address, BypassLocalAddresses: false), "Settings › Network"),
        });

        var result = await runner.RunAsync(CancellationToken.None);

        Assert.Equal(0, result.Totals.Errors);
        Assert.Equal(2, proxy.Requests.Count);
        Assert.All(proxy.Requests, request => Assert.Equal("http://api.example.test/pets", request.Target));
    }

    [Fact]
    public async Task ResponseBodiesAreCountedButNotKept()
    {
        var big = new string('x', 200_000);
        await using var server = new KeepAliveServer((_, _) => (200, big));
        var runner = LoadTesting.Runner(LoadTesting.Collection(server.Address, LoadTesting.Get("Big", "/big")), new ApiLoadPlan { VirtualUsers = 2, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 5 });

        var result = await runner.RunAsync(CancellationToken.None);

        Assert.Equal(10L * 200_000, result.Totals.Bytes);
        Assert.DoesNotContain(typeof(ApiLoadSnapshot).GetProperties().Concat(typeof(ApiLoadFigures).GetProperties()), property => property.PropertyType == typeof(byte[]) || property.PropertyType == typeof(string) && property.Name.Contains("Body", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DrainingKeepsNothingUnlessAskedAndThenOnlyTheStart()
    {
        var bytes = new byte[3 * 1024 * 1024];
        using (var content = new ByteArrayContent(bytes))
            Assert.Equal((bytes.LongLength, (byte[]?)null), await ApiLoadRunner.DrainAsync(content, keep: false, CancellationToken.None));
        using (var content = new ByteArrayContent(bytes))
        {
            var (read, kept) = await ApiLoadRunner.DrainAsync(content, keep: true, CancellationToken.None);
            Assert.Equal(bytes.LongLength, read);
            Assert.Equal(ApiLoadRunnerOptions.MaxCheckedBodyBytes, kept!.Length);
        }
    }
}

/// <summary>What stops a run before it sends anything.</summary>
public sealed class ApiLoadRunnerRefusalTests
{
    private static FakeLoadHandler Handler() => new(TimeProvider.System, (_, _) => FakeLoadHandler.Ok(), TimeSpan.Zero);
    private static readonly ApiLoadPlan Once = new() { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 1 };

    [Fact]
    public void ACollectionWithoutRequestsCannotRun()
    {
        var error = Assert.Throws<ArgumentException>(() => LoadTesting.Runner(LoadTesting.Collection("http://shop.test"), Once));
        Assert.StartsWith("The collection has no requests to send.", error.Message);
        Assert.Throws<ArgumentException>(() => LoadTesting.Runner(LoadTesting.Collection("http://shop.test", LoadTesting.Get("Ping", "/ping")), Once, requestId: "gone"));
    }

    [Fact]
    public async Task ARequestWithoutAnOAuthTokenIsRefusedBeforeAnythingIsSent()
    {
        var handler = Handler();
        var request = LoadTesting.Get("Orders", "/orders");
        request.Auth = new ApiAuth { Kind = AuthKind.OAuth2, OAuth = new OAuthSettings { Grant = OAuthGrant.ClientCredentials } };
        var runner = LoadTesting.Runner(LoadTesting.Collection("http://shop.test", request), Once, handler: handler);

        var error = await Assert.ThrowsAsync<ApiRequestException>(() => runner.RunAsync(CancellationToken.None));

        Assert.Contains("Orders signs in with OAuth 2.0 and has no current token", error.Message);
        Assert.Equal(0, handler.Count);
    }

    [Fact]
    public async Task ACurrentOAuthTokenIsSentAsIs()
    {
        var access = TestSecrets.Make("access");
        var request = LoadTesting.Get("Orders", "/orders");
        request.Auth = new ApiAuth { Kind = AuthKind.OAuth2, OAuth = new OAuthSettings { Token = new OAuthToken { AccessToken = access, ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) } } };
        string? sent = null;
        var capturing = new FakeLoadHandler(TimeProvider.System, (message, _) =>
        {
            sent = message.Headers.Authorization?.ToString();
            return FakeLoadHandler.Ok();
        }, TimeSpan.Zero);
        var runner = LoadTesting.Runner(LoadTesting.Collection("http://shop.test", request), Once, handler: capturing);

        await runner.RunAsync(CancellationToken.None);

        Assert.Equal("Bearer " + access, sent);
    }

    [Fact]
    public async Task AnAddressThatCannotBeBuiltIsRefusedWithTheRequestsName()
    {
        var handler = Handler();
        var runner = LoadTesting.Runner(LoadTesting.Collection("http://shop.test", new ApiRequest { Name = "Nowhere", Url = "{{missing}}/x" }), Once, handler: handler);

        var error = await Assert.ThrowsAsync<ApiRequestException>(() => runner.RunAsync(CancellationToken.None));

        Assert.StartsWith("Nowhere: ", error.Message);
        Assert.Equal(0, handler.Count);
    }

    [Fact]
    public async Task AProxyThatIsNotValidIsRefused()
    {
        var handler = Handler();
        var runner = new ApiLoadRunner(LoadTesting.Collection("http://shop.test", LoadTesting.Get("Ping", "/ping")), null, null, Once, new ApiLoadRunnerOptions
        {
            CreateHandler = _ => handler,
            ResolveProxy = (_, _) => new EffectiveProxy(new ProxyConfiguration(ProxyMode.Manual, "not a proxy"), "the collection"),
        });

        var error = await Assert.ThrowsAsync<ApiRequestException>(() => runner.RunAsync(CancellationToken.None));

        Assert.Contains("(the collection)", error.Message);
        Assert.Equal(0, handler.Count);
    }

    [Fact]
    public async Task ARunnerRunsOnce()
    {
        var runner = LoadTesting.Runner(LoadTesting.Collection("http://shop.test", LoadTesting.Get("Ping", "/ping")), Once, handler: Handler());
        await runner.RunAsync(CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(CancellationToken.None));
    }

    [Fact]
    public async Task TheCallersCollectionIsNotTouched()
    {
        var collection = LoadTesting.Collection("http://shop.test", LoadTesting.Get("Ping", "/ping"));
        var before = Encoding.UTF8.GetString(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(collection, ApiJson.Options));
        var runner = LoadTesting.Runner(collection, Once, handler: Handler());
        collection.Name = "Renamed after the copy";

        var result = await runner.RunAsync(CancellationToken.None);

        Assert.Equal("Shop", result.Collection);
        Assert.Contains("\"name\": \"Shop\"", before);
    }
}
