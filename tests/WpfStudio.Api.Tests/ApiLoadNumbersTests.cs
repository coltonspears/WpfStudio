using System.Net.Sockets;
using System.Security.Authentication;
using WpfStudio.Api.Load;

namespace WpfStudio.Api.Tests;

public sealed class ApiLoadHistogramTests
{
    private static void Near(double expected, double actual, double share = 0.005) =>
        Assert.True(Math.Abs(actual - expected) <= expected * share, $"Expected {expected} within {share:P1}, got {actual}.");

    [Fact]
    public void AnEmptyHistogramReadsZero()
    {
        var histogram = new ApiLoadHistogram();
        Assert.Equal(0, histogram.Count);
        Assert.Equal(0, histogram.ValueAt(50));
        Assert.Equal(0, histogram.ValueAt(100));
    }

    [Theory]
    [InlineData(0.05)]
    [InlineData(1.234)]
    [InlineData(812)]
    [InlineData(599_999)]
    public void OneSampleReadsBackExactlyAtEveryPercentile(double value)
    {
        var histogram = new ApiLoadHistogram();
        histogram.Record(value);
        foreach (var percentile in new[] { 0.1, 50, 90, 95, 99, 100 }) Assert.Equal(value, histogram.ValueAt(percentile));
    }

    [Fact]
    public void ManyEqualSamplesReadBackExactly()
    {
        var histogram = new ApiLoadHistogram();
        for (var i = 0; i < 10_000; i++) histogram.Record(42.7);
        Assert.Equal(42.7, histogram.ValueAt(50));
        Assert.Equal(42.7, histogram.ValueAt(95));
        Assert.Equal(42.7, histogram.ValueAt(99));
        Assert.Equal(42.7, histogram.Max);
        Assert.Equal(42.7, histogram.Mean, 9);
    }

    [Fact]
    public void EvenlySpreadValuesGiveTheirNearestRankPercentilesWithinHalfAPercent()
    {
        var histogram = new ApiLoadHistogram();
        for (var i = 1; i <= 1000; i++) histogram.Record(i);
        Near(500, histogram.ValueAt(50));
        Near(900, histogram.ValueAt(90));
        Near(950, histogram.ValueAt(95));
        Near(990, histogram.ValueAt(99));
        Assert.Equal(1000, histogram.ValueAt(100));
        Assert.Equal(1, histogram.ValueAt(0.1));
    }

    [Fact]
    public void ALongTailShowsOnlyAboveItsRank()
    {
        var histogram = new ApiLoadHistogram();
        for (var i = 0; i < 990; i++) histogram.Record(10);
        for (var i = 0; i < 10; i++) histogram.Record(5000);
        Near(10, histogram.ValueAt(50));
        Near(10, histogram.ValueAt(99));
        // Rank 991 of 1000 is the first of the slow ones.
        Near(5000, histogram.ValueAt(99.1));
        Assert.Equal(5000, histogram.ValueAt(100));
    }

    [Fact]
    public void RandomDataMatchesExactPercentilesWithinHalfAPercent()
    {
        var random = new Random(7);
        var values = Enumerable.Range(0, 50_000).Select(_ => Math.Exp(random.NextDouble() * 12) * 0.2).ToArray();
        var histogram = new ApiLoadHistogram();
        foreach (var value in values) histogram.Record(value);
        Array.Sort(values);
        foreach (var percentile in new[] { 50.0, 90, 95, 99, 99.9 })
            Near(values[(int)Math.Ceiling(percentile / 100 * values.Length) - 1], histogram.ValueAt(percentile));
    }

    [Fact]
    public void BucketsGrowByOnePercentFromATenthOfAMillisecondToTenMinutes()
    {
        var histogram = new ApiLoadHistogram();
        Assert.InRange(histogram.BucketCount, 1500, 1700);
        Assert.Equal((0.0, 0.1), histogram.BoundsOf(0));
        for (var index = 1; index < histogram.BucketCount - 1; index++)
        {
            var (lower, upper) = histogram.BoundsOf(index);
            Assert.Equal(1.01, upper / lower, 9);
            Assert.Equal(index, histogram.IndexOf(lower * 1.000001));
            Assert.Equal(index, histogram.IndexOf(upper * 0.999999));
        }
        Assert.True(double.IsPositiveInfinity(histogram.BoundsOf(histogram.BucketCount - 1).Upper));
    }

    [Fact]
    public void ValuesOutsideTheRangeFallIntoTheEndBuckets()
    {
        var histogram = new ApiLoadHistogram();
        Assert.Equal(0, histogram.IndexOf(0));
        Assert.Equal(0, histogram.IndexOf(0.0999));
        Assert.Equal(1, histogram.IndexOf(0.1));
        Assert.Equal(histogram.BucketCount - 1, histogram.IndexOf(ApiLoadHistogram.HighestMilliseconds * 3));
        Assert.Equal(0, histogram.IndexOf(double.NaN));
    }

    [Fact]
    public void MemoryDoesNotGrowWithTheNumberOfSamples()
    {
        var histogram = new ApiLoadHistogram();
        var buckets = histogram.BucketCount;
        for (var i = 0; i < 200_000; i++) histogram.Record(i % 7000 * 0.37);
        Assert.Equal(buckets, histogram.BucketCount);
        Assert.Equal(200_000, histogram.Count);
    }

    [Fact]
    public void AddingHistogramsSumsTheirCountsAndKeepsTheExtremes()
    {
        var fast = new ApiLoadHistogram();
        var slow = new ApiLoadHistogram();
        for (var i = 0; i < 50; i++) fast.Record(5);
        for (var i = 0; i < 50; i++) slow.Record(500);
        var total = new ApiLoadHistogram();
        total.Add(fast);
        total.Add(slow);
        Assert.Equal(100, total.Count);
        Assert.Equal(5, total.Min);
        Assert.Equal(500, total.Max);
        Near(5, total.ValueAt(50));
        Near(500, total.ValueAt(51));
        Assert.Throws<ArgumentException>(() => total.Add(new ApiLoadHistogram(1.05)));
    }

    [Fact]
    public void NegativeTimesCountAsZero()
    {
        var histogram = new ApiLoadHistogram();
        histogram.Record(-3);
        Assert.Equal(0, histogram.Min);
        Assert.Equal(0, histogram.ValueAt(50));
    }
}

public sealed class ApiLoadPlanTests
{
    [Fact]
    public void NormalizingKeepsUsersAndTimeInsideTheHardLimits()
    {
        var plan = new ApiLoadPlan { VirtualUsers = 5000, Duration = TimeSpan.FromHours(2), Iterations = 1_000_000, RampUp = TimeSpan.FromHours(1), Pause = TimeSpan.FromHours(1) }.Normalized();
        Assert.Equal(200, plan.VirtualUsers);
        Assert.Equal(TimeSpan.FromMinutes(10), plan.Duration);
        Assert.Equal(ApiLoadPlan.MaxIterations, plan.Iterations);
        Assert.Equal(TimeSpan.FromMinutes(10), plan.RampUp);
        Assert.Equal(TimeSpan.FromMinutes(1), plan.Pause);
    }

    [Fact]
    public void NormalizingRaisesNonsenseToTheSmallestRun()
    {
        var plan = new ApiLoadPlan { VirtualUsers = -4, Duration = TimeSpan.FromSeconds(-1), Iterations = 0, RampUp = TimeSpan.FromSeconds(-5), Pause = TimeSpan.FromSeconds(-1), Percentile95Limit = TimeSpan.Zero, ErrorRateLimit = -1 }.Normalized();
        Assert.Equal(1, plan.VirtualUsers);
        Assert.Equal(TimeSpan.FromSeconds(1), plan.Duration);
        Assert.Equal(1, plan.Iterations);
        Assert.Equal(TimeSpan.Zero, plan.RampUp);
        Assert.Equal(TimeSpan.Zero, plan.Pause);
        Assert.Null(plan.Percentile95Limit);
        Assert.Null(plan.ErrorRateLimit);
    }

    [Fact]
    public void TheRampUpCannotOutlastATimedRun()
    {
        var plan = new ApiLoadPlan { Duration = TimeSpan.FromSeconds(10), RampUp = TimeSpan.FromSeconds(30) }.Normalized();
        Assert.Equal(TimeSpan.FromSeconds(10), plan.RampUp);
    }

    [Fact]
    public void TheDeadlineIsTheRunTimeOrTheHardLimit()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), new ApiLoadPlan { Duration = TimeSpan.FromSeconds(30) }.Normalized().Deadline);
        Assert.Equal(TimeSpan.FromMinutes(10), new ApiLoadPlan { StopAfter = ApiLoadStopAfter.Iterations, Duration = TimeSpan.FromSeconds(30) }.Normalized().Deadline);
    }

    [Fact]
    public void UsersStartEvenlyOverTheRampUp()
    {
        var ramp = TimeSpan.FromSeconds(10);
        Assert.Equal([0.0, 2, 4, 6, 8], Enumerable.Range(0, 5).Select(user => ApiLoadPlan.StartOffset(user, 5, ramp).TotalSeconds));
        Assert.Equal(TimeSpan.Zero, ApiLoadPlan.StartOffset(0, 1, ramp));
        Assert.Equal(TimeSpan.Zero, ApiLoadPlan.StartOffset(3, 5, TimeSpan.Zero));
        Assert.True(ApiLoadPlan.StartOffset(199, 200, ramp) < ramp);
    }

    [Fact]
    public void DescribeSaysTheLoadInWords()
    {
        Assert.Equal("10 users · 30 s · ramp-up 5 s · pause 100 ms", new ApiLoadPlan { VirtualUsers = 10, Duration = TimeSpan.FromSeconds(30), RampUp = TimeSpan.FromSeconds(5), Pause = TimeSpan.FromMilliseconds(100) }.Describe());
        Assert.Equal("1 user · 100 iterations per user", new ApiLoadPlan { VirtualUsers = 1, StopAfter = ApiLoadStopAfter.Iterations, Iterations = 100 }.Describe());
        Assert.Equal("5 users · 1 min", new ApiLoadPlan { VirtualUsers = 5, Duration = TimeSpan.FromMinutes(1) }.Describe());
    }

    [Fact]
    public void TheLoadKeyIgnoresTheLimitsButNotTheLoad()
    {
        var plan = new ApiLoadPlan { VirtualUsers = 10 };
        Assert.Equal(plan.LoadKey, (plan with { Percentile95Limit = TimeSpan.FromSeconds(1), ErrorRateLimit = 1 }).LoadKey);
        Assert.NotEqual(plan.LoadKey, (plan with { VirtualUsers = 11 }).LoadKey);
        Assert.NotEqual(plan.LoadKey, (plan with { Pause = TimeSpan.FromSeconds(1) }).LoadKey);
        Assert.NotEqual(plan.LoadKey, (plan with { StopAfter = ApiLoadStopAfter.Iterations }).LoadKey);
    }

    [Fact]
    public void NumbersAreWrittenTheSameWhateverTheCulture()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("4.2 ms", ApiLoadText.Milliseconds(4.2));
            Assert.Equal("812 ms", ApiLoadText.Milliseconds(812.4));
            Assert.Equal("1.24 s", ApiLoadText.Milliseconds(1240));
            Assert.Equal("3.2 %", ApiLoadText.Percent(3.2));
            Assert.Equal("0.25 %", ApiLoadText.Percent(0.25));
            Assert.Equal("12,345", ApiLoadText.Count(12345));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }
}

public sealed class ApiLoadVerdictTests
{
    private static ApiLoadFigures Figures(long completed, long errors, double p95, long timed = -1) =>
        new() { Name = "All requests", Completed = completed, Errors = errors, Percentile95 = p95, Timed = timed < 0 ? completed : timed };

    [Fact]
    public void ARunWithoutLimitsHasNoVerdict()
    {
        var verdict = ApiLoadVerdict.Judge(new ApiLoadPlan(), Figures(100, 50, 9000));
        Assert.Null(verdict.Passed);
        Assert.Equal("No pass or fail limits were set.", verdict.Text);
    }

    [Fact]
    public void APercentileUnderItsLimitPasses()
    {
        var verdict = ApiLoadVerdict.Judge(new ApiLoadPlan { Percentile95Limit = TimeSpan.FromMilliseconds(500) }, Figures(100, 0, 412));
        Assert.Equal(new ApiLoadVerdict(true, "Passed"), verdict);
    }

    [Fact]
    public void APercentileOverItsLimitFailsAndSaysByHowMuch()
    {
        var verdict = ApiLoadVerdict.Judge(new ApiLoadPlan { Percentile95Limit = TimeSpan.FromMilliseconds(500) }, Figures(100, 0, 812));
        Assert.Equal(new ApiLoadVerdict(false, "Failed: 95th percentile 812 ms is over 500 ms"), verdict);
    }

    [Fact]
    public void APercentileExactlyAtItsLimitIsNotUnderIt()
    {
        var verdict = ApiLoadVerdict.Judge(new ApiLoadPlan { Percentile95Limit = TimeSpan.FromSeconds(1) }, Figures(10, 0, 1000));
        Assert.Equal("Failed: 95th percentile 1.00 s is not under 1.00 s", verdict.Text);
    }

    [Fact]
    public void AnErrorRateUnderItsLimitPassesAndOverItFails()
    {
        var plan = new ApiLoadPlan { ErrorRateLimit = 1 };
        Assert.True(ApiLoadVerdict.Judge(plan, Figures(1000, 9, 10)).Passed);
        Assert.Equal("Failed: errors 3.2 % are over 1 %", ApiLoadVerdict.Judge(plan, Figures(1000, 32, 10)).Text);
    }

    [Fact]
    public void ZeroPercentAllowsNoErrorAtAll()
    {
        var plan = new ApiLoadPlan { ErrorRateLimit = 0 };
        Assert.True(ApiLoadVerdict.Judge(plan, Figures(1000, 0, 10)).Passed);
        Assert.Equal("Failed: 1 request failed, and none may", ApiLoadVerdict.Judge(plan, Figures(1000, 1, 10)).Text);
        Assert.Equal("Failed: 3 requests failed, and none may", ApiLoadVerdict.Judge(plan, Figures(1000, 3, 10)).Text);
    }

    [Fact]
    public void BothLimitsFailingAreBothNamed()
    {
        var plan = new ApiLoadPlan { Percentile95Limit = TimeSpan.FromMilliseconds(250), ErrorRateLimit = 5 };
        Assert.Equal("Failed: 95th percentile 300 ms is over 250 ms; errors 10 % are over 5 %", ApiLoadVerdict.Judge(plan, Figures(100, 10, 300)).Text);
    }

    [Fact]
    public void ARunWhereNothingCompletedFailsItsLimits()
    {
        Assert.Equal(new ApiLoadVerdict(false, "Failed: no request completed."), ApiLoadVerdict.Judge(new ApiLoadPlan { ErrorRateLimit = 5 }, Figures(0, 0, 0)));
        Assert.Equal("Failed: no response arrived to time", ApiLoadVerdict.Judge(new ApiLoadPlan { Percentile95Limit = TimeSpan.FromSeconds(1) }, Figures(10, 10, 0, timed: 0)).Text);
    }
}

public sealed class ApiLoadFailureTests
{
    [Theory]
    [InlineData(HttpRequestError.NameResolutionError, ApiLoadFailure.Dns)]
    [InlineData(HttpRequestError.SecureConnectionError, ApiLoadFailure.Tls)]
    [InlineData(HttpRequestError.ConnectionError, ApiLoadFailure.Connection)]
    [InlineData(HttpRequestError.ResponseEnded, ApiLoadFailure.Connection)]
    [InlineData(HttpRequestError.ProxyTunnelError, ApiLoadFailure.Other)]
    [InlineData(HttpRequestError.InvalidResponse, ApiLoadFailure.Other)]
    public void HttpErrorsAreSortedByWhatWentWrong(HttpRequestError error, ApiLoadFailure expected) =>
        Assert.Equal(expected, ApiLoadFailures.Classify(new HttpRequestException(error, "failed")));

    [Theory]
    [InlineData(SocketError.ConnectionRefused, ApiLoadFailure.Connection)]
    [InlineData(SocketError.ConnectionReset, ApiLoadFailure.Connection)]
    [InlineData(SocketError.HostNotFound, ApiLoadFailure.Dns)]
    [InlineData(SocketError.TryAgain, ApiLoadFailure.Dns)]
    [InlineData(SocketError.TimedOut, ApiLoadFailure.TimedOut)]
    [InlineData(SocketError.OperationAborted, ApiLoadFailure.Cancelled)]
    public void AnUnknownHttpErrorIsSortedByTheSocketErrorUnderIt(SocketError socket, ApiLoadFailure expected) =>
        Assert.Equal(expected, ApiLoadFailures.Classify(new HttpRequestException("failed", new IOException("broken", new SocketException((int)socket)))));

    [Fact]
    public void AFailedHandshakeIsTls() =>
        Assert.Equal(ApiLoadFailure.Tls, ApiLoadFailures.Classify(new HttpRequestException("failed", new AuthenticationException("bad certificate"))));

    [Fact]
    public void ABodyThatBreaksOffIsAConnectionFailure()
    {
        Assert.Equal(ApiLoadFailure.Connection, ApiLoadFailures.Classify(new HttpIOException(HttpRequestError.ResponseEnded, "ended")));
        Assert.Equal(ApiLoadFailure.Connection, ApiLoadFailures.Classify(new IOException("broken pipe")));
    }

    [Fact]
    public void AnythingElseIsOther()
    {
        Assert.Equal(ApiLoadFailure.Other, ApiLoadFailures.Classify(new InvalidOperationException("odd")));
        Assert.Equal(ApiLoadFailure.TimedOut, ApiLoadFailures.Classify(new TimeoutException()));
    }

    [Fact]
    public void EveryKindHasWords()
    {
        foreach (var kind in Enum.GetValues<ApiLoadFailure>()) Assert.False(string.IsNullOrWhiteSpace(ApiLoadFailures.Describe(kind)));
        Assert.Equal(Enum.GetValues<ApiLoadFailure>().Length, Enum.GetValues<ApiLoadFailure>().Select(ApiLoadFailures.Describe).Distinct().Count());
    }

    [Theory]
    [InlineData(200, false)]
    [InlineData(304, false)]
    [InlineData(399, false)]
    [InlineData(400, true)]
    [InlineData(503, true)]
    public void StatusesFromFourHundredUpAreErrors(int status, bool error) => Assert.Equal(error, ApiLoadFailures.IsErrorStatus(status));
}

public sealed class ApiLoadRecorderTests
{
    private static ApiLoadRecorder Two() => new([("a", "Ping", "GET"), ("b", "Account / Log in", "POST")]);

    [Fact]
    public void TotalsAddUpTheRequestsAndEachRequestHasItsRow()
    {
        var recorder = Two();
        for (var i = 0; i < 30; i++) recorder.Record(0, TimeSpan.FromSeconds(i / 10.0), 200, ApiLoadFailure.None, 10, 100);
        for (var i = 0; i < 10; i++) recorder.Record(1, TimeSpan.FromSeconds(i / 10.0), 500, ApiLoadFailure.HttpStatus, 100, 50);
        var (totals, rows, _) = recorder.Read(TimeSpan.FromSeconds(4));
        Assert.Equal(40, totals.Completed);
        Assert.Equal(10, totals.Errors);
        Assert.Equal(25, totals.ErrorRate);
        Assert.Equal(10, totals.RequestsPerSecond);
        Assert.Equal(3500, totals.Bytes);
        Assert.Equal([new ApiLoadCount("200", 30), new ApiLoadCount("500", 10)], totals.StatusCodes);
        Assert.Equal([new ApiLoadCount(ApiLoadFailures.Describe(ApiLoadFailure.HttpStatus), 10)], totals.Failures);
        Assert.Equal(2, rows.Count);
        Assert.Equal(("Ping", "GET", 30L, 0L), (rows[0].Name, rows[0].Method, rows[0].Completed, rows[0].Errors));
        Assert.Equal(("Account / Log in", "POST", 10L, 10L), (rows[1].Name, rows[1].Method, rows[1].Completed, rows[1].Errors));
        Assert.Equal(100, rows[1].Percentile95);
    }

    [Fact]
    public void ASingleRequestHasNoSeparateRows()
    {
        var recorder = new ApiLoadRecorder([("a", "Ping", "GET")]);
        recorder.Record(0, TimeSpan.Zero, 200, ApiLoadFailure.None, 1, 0);
        Assert.Empty(recorder.Read(TimeSpan.FromSeconds(1)).Requests);
    }

    [Fact]
    public void RequestsCutOffByTheEndAreCountedApartFromErrors()
    {
        var recorder = Two();
        recorder.Record(0, TimeSpan.Zero, 200, ApiLoadFailure.None, 5, 0);
        recorder.Record(0, TimeSpan.Zero, null, ApiLoadFailure.Cancelled, null, 0);
        var (totals, _, seconds) = recorder.Read(TimeSpan.FromSeconds(1));
        Assert.Equal((1L, 0L, 1L, 0.0), (totals.Completed, totals.Errors, totals.Cancelled, totals.ErrorRate));
        Assert.Contains(new ApiLoadCount(ApiLoadFailures.Describe(ApiLoadFailure.Cancelled), 1), totals.Failures);
        Assert.Equal(1, Assert.Single(seconds).Requests);
    }

    [Fact]
    public void FailuresWithoutAResponseAreNotTimed()
    {
        var recorder = Two();
        recorder.Record(0, TimeSpan.Zero, null, ApiLoadFailure.Connection, null, 0);
        recorder.Record(0, TimeSpan.Zero, 200, ApiLoadFailure.None, 20, 0);
        var totals = recorder.Read(TimeSpan.FromSeconds(1)).Totals;
        Assert.Equal((2L, 1L, 1L), (totals.Completed, totals.Errors, totals.Timed));
        Assert.Equal(20, totals.Median);
    }

    [Fact]
    public void ThePerSecondSeriesListsEmptySecondsAndStopsAtTheHardLimit()
    {
        var recorder = Two();
        recorder.Record(0, TimeSpan.FromSeconds(0.5), 200, ApiLoadFailure.None, 10, 0);
        recorder.Record(0, TimeSpan.FromSeconds(2.5), 500, ApiLoadFailure.HttpStatus, 30, 0);
        var seconds = recorder.Read(TimeSpan.FromSeconds(3)).Seconds;
        Assert.Equal([new ApiLoadSecond(1, 1, 0, 10, 1), new ApiLoadSecond(2, 0, 0, 0, 0), new ApiLoadSecond(3, 1, 1, 30, 1)], seconds);
        // Only whole seconds are asked for while the run goes on.
        Assert.Single(recorder.Read(TimeSpan.FromSeconds(1.5), throughSecond: 0).Seconds);

        recorder.Record(0, TimeSpan.FromHours(5), 200, ApiLoadFailure.None, 1, 0);
        Assert.Equal(ApiLoadRecorder.MaxSeconds, recorder.Read(TimeSpan.FromHours(5)).Seconds.Count);
    }

    [Fact]
    public void RecordingFromManyThreadsLosesNothing()
    {
        var recorder = Two();
        Parallel.For(0, 20_000, i => recorder.Record(i % 2, TimeSpan.FromMilliseconds(i % 3000), 200, ApiLoadFailure.None, i % 100 + 1, 1));
        var totals = recorder.Read(TimeSpan.FromSeconds(3)).Totals;
        Assert.Equal(20_000, totals.Completed);
        Assert.Equal(20_000, totals.Timed);
        Assert.Equal(20_000, totals.Bytes);
    }
}
