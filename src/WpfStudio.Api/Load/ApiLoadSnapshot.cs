namespace WpfStudio.Api.Load;

/// <summary>A label and how many times it happened: a status code, or a kind of failure.</summary>
public sealed record ApiLoadCount(string Label, long Count);

/// <summary>One second of a run, for the chart and the export.</summary>
/// <param name="Second">Counted from 1: the first second of the run is second 1.</param>
/// <param name="Timed">Responses of that second that arrived in full; with none, <paramref name="Percentile95"/> is 0 and means nothing.</param>
public sealed record ApiLoadSecond(int Second, long Requests, long Errors, double Percentile95, long Timed);

/// <summary>The numbers of all requests of a run, or of one request when every request runs in order.</summary>
public sealed class ApiLoadFigures
{
    /// <summary>"All requests", or the request's folder path and name.</summary>
    public string Name { get; init; } = "";
    /// <summary>The request's id; empty for the totals.</summary>
    public string RequestId { get; init; } = "";
    public string Method { get; init; } = "";
    /// <summary>Requests that came back or failed; those cut off when the run stopped are in <see cref="Cancelled"/> instead.</summary>
    public long Completed { get; init; }
    /// <summary>Requests that failed: an error status, a failed test, or no response.</summary>
    public long Errors { get; init; }
    public long Cancelled { get; init; }
    /// <summary>
    /// Responses whose body-reading tests could not be judged because the body was over what a run keeps; in
    /// <see cref="Completed"/>, but neither passed nor failed, and left out of <see cref="ErrorRate"/>.
    /// </summary>
    public long Unchecked { get; init; }
    /// <summary>Response bytes read (and thrown away).</summary>
    public long Bytes { get; init; }
    public double RequestsPerSecond { get; init; }
    /// <summary>Requests whose response arrived in full, whose times the percentiles are of.</summary>
    public long Timed { get; init; }
    public double Median { get; init; }
    public double Percentile90 { get; init; }
    public double Percentile95 { get; init; }
    public double Percentile99 { get; init; }
    public double Slowest { get; init; }
    /// <summary>By status code, the most frequent first.</summary>
    public IReadOnlyList<ApiLoadCount> StatusCodes { get; init; } = [];
    /// <summary>By kind of failure, the most frequent first; requests cut off by the end of the run are listed too.</summary>
    public IReadOnlyList<ApiLoadCount> Failures { get; init; } = [];

    /// <summary>Completed requests whose outcome is known: all of them but <see cref="Unchecked"/>.</summary>
    public long Judged => Completed - Unchecked;

    /// <summary>The share of judged requests that failed, in percent.</summary>
    public double ErrorRate => Judged <= 0 ? 0 : 100.0 * Errors / Judged;
}

/// <summary>Whether a run met its limits, and the line that says so.</summary>
/// <param name="Passed">Null when the run had no limits to meet, or has not finished.</param>
public sealed record ApiLoadVerdict(bool? Passed, string Text)
{
    /// <summary>
    /// "Passed", or "Failed: 95th percentile 812 ms is over 500 ms" with each limit that was not met. A run with no
    /// limits gets no verdict; a stopped run is judged on what it sent. Responses whose tests could not be judged are
    /// named after the verdict, and an error limit cannot pass when no response could be judged at all.
    /// </summary>
    public static ApiLoadVerdict Judge(ApiLoadPlan plan, ApiLoadFigures totals)
    {
        if (plan.Percentile95Limit is null && plan.ErrorRateLimit is null) return new(null, "No pass or fail limits were set.");
        if (totals.Completed == 0) return new(false, "Failed: no request completed.");
        var failures = new List<string>();
        if (plan.Percentile95Limit is { } latency)
        {
            var limit = latency.TotalMilliseconds;
            if (totals.Timed == 0) failures.Add("no response arrived to time");
            else if (totals.Percentile95 >= limit)
                failures.Add($"95th percentile {ApiLoadText.Milliseconds(totals.Percentile95)} is {(totals.Percentile95 > limit ? "over" : "not under")} {ApiLoadText.Milliseconds(limit)}");
        }
        if (plan.ErrorRateLimit is { } allowed)
        {
            if (totals.Judged <= 0) failures.Add("no response could be checked");
            else if (allowed == 0 && totals.Errors > 0) failures.Add(totals.Errors == 1 ? "1 request failed, and none may" : $"{ApiLoadText.Count(totals.Errors)} requests failed, and none may");
            else if (allowed > 0 && totals.ErrorRate >= allowed)
                failures.Add($"errors {ApiLoadText.Percent(totals.ErrorRate)} are {(totals.ErrorRate > allowed ? "over" : "not under")} {ApiLoadText.Percent(allowed)}");
        }
        var notChecked = totals.Unchecked switch
        {
            0 => "",
            1 => ". 1 response was not checked: its body is over 1 MB, more than a load run keeps",
            var count => $". {ApiLoadText.Count(count)} responses were not checked: their bodies are over 1 MB, more than a load run keeps",
        };
        return failures.Count == 0 ? new(true, "Passed" + notChecked) : new(false, "Failed: " + string.Join("; ", failures) + notChecked);
    }
}

/// <summary>A run's numbers at one moment: twice a second while it runs, and once at the end.</summary>
public sealed class ApiLoadSnapshot
{
    public required ApiLoadPlan Plan { get; init; }
    public string Collection { get; init; } = "";
    public string CollectionId { get; init; } = "";
    /// <summary>The request that was run, or "Every request in order".</summary>
    public string Target { get; init; } = "";
    /// <summary>The request's id, or null when every request ran in order.</summary>
    public string? RequestId { get; init; }
    public string Environment { get; init; } = "";
    public string EnvironmentId { get; init; } = "";
    public DateTimeOffset StartedAt { get; init; }
    public TimeSpan Elapsed { get; init; }
    public int ActiveUsers { get; init; }
    public required ApiLoadFigures Totals { get; init; }
    /// <summary>One row per request when every request runs in order; empty for a single request.</summary>
    public IReadOnlyList<ApiLoadFigures> Requests { get; init; } = [];
    public IReadOnlyList<ApiLoadSecond> Seconds { get; init; } = [];
    public bool Finished { get; init; }
    /// <summary>Stopped before its time or iterations were up, by Stop or by the hard time limit.</summary>
    public bool Stopped { get; init; }
    public required ApiLoadVerdict Verdict { get; init; }

    /// <summary>"Shop · Every request in order · Staging".</summary>
    public string Title => string.Join(" · ", new[] { Collection, Target, Environment }.Where(part => part.Length > 0));
}
