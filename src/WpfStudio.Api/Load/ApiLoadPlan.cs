using System.Globalization;

namespace WpfStudio.Api.Load;

/// <summary>What ends a load run: a length of time, or a number of passes each virtual user makes.</summary>
public enum ApiLoadStopAfter { Time, Iterations }

/// <summary>
/// How much load a run puts on a server and when it passes. Whatever the values, <see cref="Normalized"/> keeps them
/// inside the hard limits: at most <see cref="MaxVirtualUsers"/> users and <see cref="MaxDuration"/>, so a slip in a
/// saved file or a caller cannot turn the IDE into a flood.
/// </summary>
public sealed record ApiLoadPlan
{
    public const int MaxVirtualUsers = 200;
    public const int MaxIterations = 10_000;
    public static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan MaxPause = TimeSpan.FromMinutes(1);

    /// <summary>How many loops send at the same time, each waiting for its response before the next request.</summary>
    public int VirtualUsers { get; init; } = 10;
    public ApiLoadStopAfter StopAfter { get; init; } = ApiLoadStopAfter.Time;
    /// <summary>The whole run, ramp-up included, when it stops after a time.</summary>
    public TimeSpan Duration { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>Passes each user makes when it stops after iterations; a pass sends every chosen request once.</summary>
    public int Iterations { get; init; } = 100;
    /// <summary>The users start evenly over this time, so a cold server is not hit by all of them at once.</summary>
    public TimeSpan RampUp { get; init; }
    /// <summary>What each user waits after a response before it sends again.</summary>
    public TimeSpan Pause { get; init; }
    /// <summary>The run fails when the 95th percentile response time is not under this; null for no limit.</summary>
    public TimeSpan? Percentile95Limit { get; init; }
    /// <summary>The run fails when the share of failed requests, in percent, is not under this (0 allows none); null for no limit.</summary>
    public double? ErrorRateLimit { get; init; }

    /// <summary>The plan with every value inside the engine's limits.</summary>
    public ApiLoadPlan Normalized()
    {
        var duration = Clamp(Duration, TimeSpan.FromSeconds(1), MaxDuration);
        return this with
        {
            VirtualUsers = Math.Clamp(VirtualUsers, 1, MaxVirtualUsers),
            StopAfter = Enum.IsDefined(StopAfter) ? StopAfter : ApiLoadStopAfter.Time,
            Duration = duration,
            Iterations = Math.Clamp(Iterations, 1, MaxIterations),
            RampUp = Clamp(RampUp, TimeSpan.Zero, StopAfter == ApiLoadStopAfter.Time ? duration : MaxDuration),
            Pause = Clamp(Pause, TimeSpan.Zero, MaxPause),
            Percentile95Limit = Percentile95Limit is { } limit && limit > TimeSpan.Zero ? limit : null,
            ErrorRateLimit = ErrorRateLimit is { } rate && rate >= 0 && !double.IsNaN(rate) ? Math.Min(rate, 100) : null,
        };
    }

    /// <summary>The longest the run may last: its time, or the hard limit when it counts iterations.</summary>
    public TimeSpan Deadline => StopAfter == ApiLoadStopAfter.Time ? Duration : MaxDuration;

    /// <summary>
    /// The load without the limits: two runs with the same key put the same load on the server, so their numbers can be
    /// compared. The pass and fail limits are left out on purpose: changing them does not change the load.
    /// </summary>
    public string LoadKey => string.Join('|', VirtualUsers.ToString(CultureInfo.InvariantCulture), StopAfter.ToString(),
        StopAfter == ApiLoadStopAfter.Time ? ((long)Duration.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) : Iterations.ToString(CultureInfo.InvariantCulture),
        ((long)RampUp.TotalMilliseconds).ToString(CultureInfo.InvariantCulture), ((long)Pause.TotalMilliseconds).ToString(CultureInfo.InvariantCulture));

    /// <summary>"10 users · 30 s · ramp-up 5 s · pause 100 ms".</summary>
    public string Describe()
    {
        var parts = new List<string>
        {
            VirtualUsers == 1 ? "1 user" : VirtualUsers.ToString(CultureInfo.InvariantCulture) + " users",
            StopAfter == ApiLoadStopAfter.Time ? ApiLoadText.Span(Duration) : Iterations.ToString(CultureInfo.InvariantCulture) + (Iterations == 1 ? " iteration" : " iterations") + " per user",
        };
        if (RampUp > TimeSpan.Zero) parts.Add("ramp-up " + ApiLoadText.Span(RampUp));
        if (Pause > TimeSpan.Zero) parts.Add("pause " + ApiLoadText.Span(Pause));
        return string.Join(" · ", parts);
    }

    /// <summary>When user <paramref name="user"/> (counted from 0) of <paramref name="users"/> starts: evenly over the ramp-up, the first at once.</summary>
    public static TimeSpan StartOffset(int user, int users, TimeSpan rampUp) =>
        users <= 1 || rampUp <= TimeSpan.Zero ? TimeSpan.Zero : TimeSpan.FromTicks(rampUp.Ticks / users * Math.Clamp(user, 0, users - 1));

    private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max) => value < min ? min : value > max ? max : value;
}

/// <summary>How load run numbers are written: the same in the overlay, the summary and the history, whatever the machine's culture.</summary>
public static class ApiLoadText
{
    /// <summary>"4.2 ms", "812 ms", "1.24 s".</summary>
    public static string Milliseconds(double milliseconds) => milliseconds switch
    {
        < 10 => milliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms",
        < 1000 => Math.Round(milliseconds, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + " ms",
        < 60_000 => (milliseconds / 1000).ToString("0.00", CultureInfo.InvariantCulture) + " s",
        _ => (milliseconds / 1000).ToString("0", CultureInfo.InvariantCulture) + " s",
    };

    /// <summary>"100 ms", "30 s", "1 min", "1 min 30 s".</summary>
    public static string Span(TimeSpan span)
    {
        if (span < TimeSpan.FromSeconds(1)) return ((long)span.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + " ms";
        if (span < TimeSpan.FromMinutes(1)) return (span.TotalSeconds % 1 == 0 ? ((long)span.TotalSeconds).ToString(CultureInfo.InvariantCulture) : span.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture)) + " s";
        var minutes = (long)span.TotalMinutes;
        return minutes.ToString(CultureInfo.InvariantCulture) + " min" + (span.Seconds > 0 ? " " + span.Seconds.ToString(CultureInfo.InvariantCulture) + " s" : "");
    }

    /// <summary>A share in percent: "0 %", "0.25 %", "3.2 %", "100 %".</summary>
    public static string Percent(double percent) => (percent switch
    {
        0 => "0",
        < 1 => percent.ToString("0.##", CultureInfo.InvariantCulture),
        < 10 => percent.ToString("0.#", CultureInfo.InvariantCulture),
        _ => Math.Round(percent).ToString("0", CultureInfo.InvariantCulture),
    }) + " %";

    public static string Count(long count) => count.ToString("#,0", CultureInfo.InvariantCulture);

    public static string Rate(double perSecond) => perSecond.ToString(perSecond < 10 ? "0.0" : "#,0", CultureInfo.InvariantCulture);
}
