namespace WpfStudio.Api.Load;

/// <summary>
/// Collects the outcome of every request of a run, from every virtual user at once. Memory is fixed by the number of
/// requests in the plan and the length of the run, never by how many requests were sent: times go into histograms,
/// and the per-second series stops at the hard time limit.
/// </summary>
public sealed class ApiLoadRecorder
{
    /// <summary>The per-second series is cut here: the hard time limit, and a little room for requests in flight at its end.</summary>
    public static readonly int MaxSeconds = (int)ApiLoadPlan.MaxDuration.TotalSeconds + 2;
    /// <summary>Per-second percentiles feed only the chart, so their buckets are coarser: 5 % wide.</summary>
    internal const double SecondGrowth = 1.05;

    private readonly Lock _gate = new();
    private readonly Bucket[] _requests;
    private readonly SecondCell?[] _seconds = new SecondCell?[MaxSeconds];
    private int _lastSecond = -1;

    /// <param name="requests">The requests of the run, in order: their ids, display names and methods.</param>
    public ApiLoadRecorder(IReadOnlyList<(string Id, string Name, string Method)> requests)
    {
        _requests = [.. requests.Select(request => new Bucket(request.Id, request.Name, request.Method))];
    }

    public int RequestCount => _requests.Length;

    /// <summary>Records one request.</summary>
    /// <param name="request">Its index in the list given to the constructor.</param>
    /// <param name="at">When it ended, from the start of the run.</param>
    /// <param name="milliseconds">Time to the last byte of the response, when one arrived in full.</param>
    public void Record(int request, TimeSpan at, int? status, ApiLoadFailure failure, double? milliseconds, long bytes)
    {
        lock (_gate)
        {
            var bucket = _requests[request];
            bucket.Bytes += bytes;
            if (status is { } code) bucket.Statuses[code] = bucket.Statuses.GetValueOrDefault(code) + 1;
            if (failure != ApiLoadFailure.None) bucket.Failures[failure] = bucket.Failures.GetValueOrDefault(failure) + 1;
            if (failure == ApiLoadFailure.Cancelled)
            {
                bucket.Cancelled++;
                return;
            }
            bucket.Completed++;
            if (failure == ApiLoadFailure.NotChecked) bucket.Unchecked++;
            else if (failure != ApiLoadFailure.None) bucket.Errors++;
            if (milliseconds is { } time) bucket.Times.Record(time);
            var second = Math.Clamp((int)Math.Floor(Math.Max(0, at.TotalSeconds)), 0, MaxSeconds - 1);
            var cell = _seconds[second] ??= new SecondCell();
            cell.Requests++;
            if (failure is not (ApiLoadFailure.None or ApiLoadFailure.NotChecked)) cell.Errors++;
            if (milliseconds is { } secondTime) cell.Times.Record(secondTime);
            _lastSecond = Math.Max(_lastSecond, second);
        }
    }

    /// <summary>The numbers so far.</summary>
    /// <param name="elapsed">How long the run has lasted, which requests per second are worked out over.</param>
    /// <param name="throughSecond">The per-second series up to and including this second (0-based); seconds with nothing in them are listed as empty.</param>
    public (ApiLoadFigures Totals, IReadOnlyList<ApiLoadFigures> Requests, IReadOnlyList<ApiLoadSecond> Seconds) Read(TimeSpan elapsed, int? throughSecond = null)
    {
        lock (_gate)
        {
            var seconds = Math.Max(elapsed.TotalSeconds, 0.001);
            var total = new Bucket("", "All requests", "");
            foreach (var bucket in _requests) total.Add(bucket);
            var rows = _requests.Length > 1 ? _requests.Select(bucket => bucket.Figures(seconds)).ToList() : [];
            var last = Math.Min(throughSecond ?? _lastSecond, MaxSeconds - 1);
            var series = new List<ApiLoadSecond>(Math.Max(0, last + 1));
            for (var i = 0; i <= last; i++)
                series.Add(_seconds[i] is { } cell ? new ApiLoadSecond(i + 1, cell.Requests, cell.Errors, cell.Times.ValueAt(95), cell.Times.Count) : new ApiLoadSecond(i + 1, 0, 0, 0, 0));
            return (total.Figures(seconds), rows, series);
        }
    }

    private sealed class Bucket(string id, string name, string method)
    {
        public ApiLoadHistogram Times { get; } = new();
        public Dictionary<int, long> Statuses { get; } = [];
        public Dictionary<ApiLoadFailure, long> Failures { get; } = [];
        public long Completed { get; set; }
        public long Errors { get; set; }
        public long Cancelled { get; set; }
        public long Unchecked { get; set; }
        public long Bytes { get; set; }

        public void Add(Bucket other)
        {
            Times.Add(other.Times);
            foreach (var (code, count) in other.Statuses) Statuses[code] = Statuses.GetValueOrDefault(code) + count;
            foreach (var (kind, count) in other.Failures) Failures[kind] = Failures.GetValueOrDefault(kind) + count;
            Completed += other.Completed;
            Errors += other.Errors;
            Cancelled += other.Cancelled;
            Unchecked += other.Unchecked;
            Bytes += other.Bytes;
        }

        public ApiLoadFigures Figures(double seconds) => new()
        {
            Name = name, RequestId = id, Method = method,
            Completed = Completed, Errors = Errors, Cancelled = Cancelled, Unchecked = Unchecked, Bytes = Bytes,
            RequestsPerSecond = Completed / seconds,
            Timed = Times.Count,
            Median = Times.ValueAt(50), Percentile90 = Times.ValueAt(90), Percentile95 = Times.ValueAt(95), Percentile99 = Times.ValueAt(99), Slowest = Times.Max,
            StatusCodes = [.. Statuses.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).Select(pair => new ApiLoadCount(pair.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), pair.Value))],
            Failures = [.. Failures.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).Select(pair => new ApiLoadCount(ApiLoadFailures.Describe(pair.Key), pair.Value))],
        };
    }

    private sealed class SecondCell
    {
        public ApiLoadHistogram Times { get; } = new(SecondGrowth);
        public long Requests { get; set; }
        public long Errors { get; set; }
    }
}
