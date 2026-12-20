using System.Text.Json;
using WpfStudio.Api.Load;

namespace WpfStudio.Api.Tests;

public sealed class ApiLoadHistoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ApiLoadHistoryTests-" + Guid.NewGuid().ToString("N"));
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "Some folder with spaces", "Shop.sln");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static ApiLoadRecord Record(double p95, string requestId = "r1", int users = 10, bool stopped = false, long completed = 100, long errors = 0, string environment = "") => new()
    {
        CollectionId = "c1", Collection = "Shop", RequestId = requestId, Target = "Ping", EnvironmentId = environment,
        Plan = new ApiLoadPlan { VirtualUsers = users }.Normalized(), Completed = completed, Errors = errors, Percentile95 = p95, Stopped = stopped,
    };

    [Fact]
    public async Task OnlyTheLastTwentyRunsAreKept()
    {
        var history = new ApiLoadHistory(_root);
        for (var i = 1; i <= 25; i++) await history.AddAsync(_workspace, Record(i), CancellationToken.None);

        var kept = await history.LoadAsync(_workspace, CancellationToken.None);

        Assert.Equal(ApiLoadHistory.Kept, kept.Count);
        Assert.Equal(Enumerable.Range(6, 20).Select(i => (double)i), kept.Select(record => record.Percentile95));
    }

    [Fact]
    public async Task ARunIsComparedWithTheLatestRunOfTheSameRequestAndLoad()
    {
        var history = new ApiLoadHistory(_root);
        Assert.Null(await history.AddAsync(_workspace, Record(100), CancellationToken.None));
        await history.AddAsync(_workspace, Record(200), CancellationToken.None);
        await history.AddAsync(_workspace, Record(999, users: 50), CancellationToken.None);
        await history.AddAsync(_workspace, Record(999, requestId: "other"), CancellationToken.None);
        await history.AddAsync(_workspace, Record(999, environment: "staging"), CancellationToken.None);
        await history.AddAsync(_workspace, Record(999, stopped: true), CancellationToken.None);

        var previous = await history.AddAsync(_workspace, Record(240), CancellationToken.None);

        Assert.Equal(200, previous!.Percentile95);
    }

    [Fact]
    public async Task EveryRequestInOrderIsComparedOnlyWithItself()
    {
        var history = new ApiLoadHistory(_root);
        await history.AddAsync(_workspace, Record(100, requestId: "r1"), CancellationToken.None);
        var all = Record(300);
        all.RequestId = null;
        Assert.Null(await history.AddAsync(_workspace, all, CancellationToken.None));
    }

    [Fact]
    public async Task EachWorkspaceKeepsItsOwnRuns()
    {
        var history = new ApiLoadHistory(_root);
        await history.AddAsync(_workspace, Record(100), CancellationToken.None);
        await history.AddAsync(null, Record(500), CancellationToken.None);

        Assert.Equal([100.0], (await history.LoadAsync(_workspace, CancellationToken.None)).Select(record => record.Percentile95));
        Assert.Equal([500.0], (await history.LoadAsync(null, CancellationToken.None)).Select(record => record.Percentile95));
        Assert.Equal(_root, Path.GetDirectoryName(history.FileFor(_workspace)));
        Assert.EndsWith(ApiLoadHistory.NoWorkspaceKey + ".json", history.FileFor(" "), StringComparison.Ordinal);
        Assert.NotEqual(history.FileFor(_workspace), history.FileFor(_workspace + "x"));
    }

    [Fact]
    public async Task AnUnreadableFileReadsAsEmptyAndIsReplaced()
    {
        var history = new ApiLoadHistory(_root);
        Directory.CreateDirectory(_root);
        await File.WriteAllTextAsync(history.FileFor(_workspace), "{ not json");

        Assert.Empty(await history.LoadAsync(_workspace, CancellationToken.None));
        Assert.Null(await history.AddAsync(_workspace, Record(100), CancellationToken.None));
        Assert.Single(await history.LoadAsync(_workspace, CancellationToken.None));
    }

    [Fact]
    public async Task ThePlanSurvivesTheRoundTrip()
    {
        var history = new ApiLoadHistory(_root);
        var record = Record(100);
        record.Plan = new ApiLoadPlan { VirtualUsers = 25, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 100, RampUp = TimeSpan.FromSeconds(5), Pause = TimeSpan.FromMilliseconds(500), Percentile95Limit = TimeSpan.FromSeconds(1), ErrorRateLimit = 1 };
        await history.AddAsync(_workspace, record, CancellationToken.None);

        var loaded = Assert.Single(await history.LoadAsync(_workspace, CancellationToken.None));

        Assert.Equal(record.Plan, loaded.Plan);
        Assert.Equal(record.Id, loaded.Id);
    }

    [Fact]
    public void TheComparisonSaysSlowerFasterOrTheSame()
    {
        Assert.Equal("95th percentile 412 ms, 18 % slower than the last run.", ApiLoadComparison.Describe(Record(412), Record(350)));
        Assert.Equal("95th percentile 300 ms, 25 % faster than the last run.", ApiLoadComparison.Describe(Record(300), Record(400)));
        Assert.Equal("95th percentile 401 ms, the same as the last run.", ApiLoadComparison.Describe(Record(401), Record(400)));
        Assert.Equal("95th percentile 412 ms; no earlier run of this request with this load to compare with.", ApiLoadComparison.Describe(Record(412), null));
        Assert.Equal("No request completed, so there is nothing to compare.", ApiLoadComparison.Describe(Record(0, completed: 0), Record(400)));
    }

    [Fact]
    public void TheComparisonNamesAChangeInErrors()
    {
        Assert.Equal("95th percentile 412 ms, 18 % slower than the last run. Errors 5 %, up from 0 %.", ApiLoadComparison.Describe(Record(412, errors: 5), Record(350)));
    }

    [Fact]
    public void ARecordTakesTheTotalsOfASnapshot()
    {
        var snapshot = new ApiLoadSnapshot
        {
            Plan = new ApiLoadPlan { Percentile95Limit = TimeSpan.FromMilliseconds(500) }, Collection = "Shop", CollectionId = "c1", Target = "Ping", RequestId = "r1",
            Elapsed = TimeSpan.FromSeconds(30.0004), Totals = new ApiLoadFigures { Completed = 10, Errors = 1, Percentile95 = 812, Median = 100, Timed = 10 },
            Verdict = new ApiLoadVerdict(false, "Failed: 95th percentile 812 ms is over 500 ms"), Finished = true,
        };

        var record = ApiLoadRecord.From(snapshot);

        Assert.Equal(("c1", "r1", 30.0, 10L, 1L, 812.0, false), (record.CollectionId, record.RequestId, record.Seconds, record.Completed, record.Errors, record.Percentile95, record.Passed));
        Assert.Equal(10, record.ErrorRate);
        Assert.DoesNotContain("\"seconds\": [", JsonSerializer.Serialize(record, WpfStudio.Api.Models.ApiJson.Options), StringComparison.Ordinal);
    }
}

public sealed class ApiLoadExportTests
{
    private static ApiLoadSnapshot Snapshot(string requestName = "Ping") => new()
    {
        Plan = new ApiLoadPlan { VirtualUsers = 10, Duration = TimeSpan.FromSeconds(30), Percentile95Limit = TimeSpan.FromMilliseconds(500) },
        Collection = "Shop", Target = ApiLoadRunner.EveryRequest, Environment = "Staging", Elapsed = TimeSpan.FromSeconds(30.2),
        Totals = new ApiLoadFigures { Name = "All requests", Completed = 1200, Errors = 12, RequestsPerSecond = 40, Timed = 1190, Median = 12.4, Percentile90 = 40, Percentile95 = 812, Percentile99 = 1500, Slowest = 2100, Bytes = 5000,
            StatusCodes = [new("200", 1190), new("503", 10)], Failures = [new(ApiLoadFailures.Describe(ApiLoadFailure.HttpStatus), 10), new(ApiLoadFailures.Describe(ApiLoadFailure.TimedOut), 2)] },
        Requests =
        [
            new ApiLoadFigures { Name = requestName, Method = "GET", Completed = 600, Timed = 600, Median = 10, Percentile95 = 20 },
            new ApiLoadFigures { Name = "Account / Log in", Method = "POST", Completed = 600, Errors = 12, Timed = 590, Median = 15, Percentile95 = 900 },
        ],
        Seconds = [new ApiLoadSecond(1, 35, 0, 15.25, 35), new ApiLoadSecond(2, 41, 2, 830, 39)],
        Finished = true,
        Verdict = new ApiLoadVerdict(false, "Failed: 95th percentile 812 ms is over 500 ms"),
    };

    [Fact]
    public void TheMarkdownSummaryHasTheVerdictTotalsAndARowPerRequest()
    {
        var markdown = ApiLoadExport.ToMarkdown(Snapshot(), "95th percentile 812 ms, 18 % slower than the last run.");

        Assert.StartsWith("### Load run: Shop · Every request in order · Staging\n", markdown, StringComparison.Ordinal);
        Assert.Contains("10 users · 30 s · 30 s in all", markdown, StringComparison.Ordinal);
        Assert.Contains("**Failed: 95th percentile 812 ms is over 500 ms**", markdown, StringComparison.Ordinal);
        Assert.Contains("18 % slower than the last run.", markdown, StringComparison.Ordinal);
        Assert.Contains("| All requests | 1,200 | 40 | 1 % | 12 ms | 40 ms | 812 ms | 1.50 s | 2.10 s |", markdown, StringComparison.Ordinal);
        Assert.Contains("| GET Ping | 600 |", markdown, StringComparison.Ordinal);
        Assert.Contains("| POST Account / Log in | 600 |", markdown, StringComparison.Ordinal);
        Assert.Contains("Status codes: 200 × 1,190, 503 × 10", markdown, StringComparison.Ordinal);
        Assert.Contains("Failures: " + ApiLoadFailures.Describe(ApiLoadFailure.HttpStatus) + " × 10", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void MarkdownCellsCannotBreakTheTable()
    {
        var markdown = ApiLoadExport.ToMarkdown(Snapshot("a | b\nc"));
        Assert.Contains("| GET a \\| b c | 600 |", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void ARowWithNoTimesShowsADash()
    {
        var snapshot = Snapshot();
        var markdown = ApiLoadExport.ToMarkdown(new ApiLoadSnapshot { Plan = snapshot.Plan, Totals = new ApiLoadFigures { Name = "All requests", Completed = 3, Errors = 3 }, Verdict = new ApiLoadVerdict(null, "No pass or fail limits were set.") });
        Assert.Contains("| All requests | 3 | 0.0 | 100 % | – | – | – | – | – |", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("**", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCsvHasTheTotalsThenThePerSecondSeries()
    {
        var lines = ApiLoadExport.ToCsv(Snapshot()).Split("\r\n");

        Assert.Equal("Request,Method,Requests,Errors,Error rate (%),Cut off,Requests per second,Median (ms),90th percentile (ms),95th percentile (ms),99th percentile (ms),Slowest (ms),Bytes,Timed responses,Not checked", lines[0]);
        Assert.Equal("All requests,,1200,12,1,0,40,12.4,40,812,1500,2100,5000,1190,0", lines[1]);
        Assert.StartsWith("Ping,GET,600,0,0,", lines[2], StringComparison.Ordinal);
        Assert.StartsWith("Account / Log in,POST,600,12,2,", lines[3], StringComparison.Ordinal);
        Assert.Equal("", lines[4]);
        Assert.Equal("Second,Requests,Errors,95th percentile (ms)", lines[5]);
        Assert.Equal("1,35,0,15.25", lines[6]);
        Assert.Equal("2,41,2,830", lines[7]);
    }

    [Fact]
    public void CsvNumbersIgnoreTheMachinesCulture()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
            Assert.Contains("1,35,0,15.25", ApiLoadExport.ToCsv(Snapshot()), StringComparison.Ordinal);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("=HYPERLINK(\"x\")", "\"'=HYPERLINK(\"\"x\"\")\"")]
    [InlineData("+1", "'+1")]
    [InlineData("-2", "'-2")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\tTab", "'\tTab")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("plain", "plain")]
    [InlineData("", "")]
    public void CsvCellsAreSafeToOpenInASpreadsheet(string value, string expected) => Assert.Equal(expected, ApiLoadExport.CsvCell(value));

    [Fact]
    public void ARequestNamedLikeAFormulaIsWrittenAsText()
    {
        var csv = ApiLoadExport.ToCsv(Snapshot("=cmd|' /C calc'!A0"));
        Assert.Contains("\r\n'=cmd|' /C calc'!A0,GET,600,", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("\n=cmd", csv, StringComparison.Ordinal);
    }
}
