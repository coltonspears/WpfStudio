using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Profiling.Tracing;

internal sealed partial class TraceAnalysis
{
    private const int MaxMarkersPerKind = 400;

    public TraceTimeline GetTimeline(TraceTimelineRequest request, CancellationToken token)
    {
        double start = Math.Clamp(request.StartMs, 0, _model.DurationMs);
        double end = request.EndMs > start ? Math.Min(request.EndMs, _model.DurationMs) : _model.DurationMs;
        if (end <= start) end = start + 1;
        int buckets = Math.Clamp(request.Buckets, 1, 4000);
        double bucketMs = (end - start) / buckets;
        // The threads worth a lane: UI and main first, then by how much they did. Idle helpers go last and are cut first.
        var order = Enumerable.Range(0, _model.Threads.Length)
            .OrderBy(i => _model.Threads[i].Kind switch { "UI" => 0, "Main" => 1, "Runtime" or "Timer" => 3, _ => 2 })
            .ThenByDescending(i => _model.Threads[i].ActiveMs + _model.Threads[i].BlockedMs).ToArray();
        int shown = Math.Min(order.Length, Math.Clamp(request.MaxThreads, 1, 256));
        var lane = new int[_model.Threads.Length];
        Array.Fill(lane, -1);
        for (int i = 0; i < shown; i++) lane[order[i]] = i;
        var weights = new float[shown * buckets * 8];
        var cpu = new float[buckets];
        var time = _model.SampleTime;
        // A sample taken just before the window still covers its first moments.
        int first = LowerBound(time, start - Math.Max(_model.SampleIntervalMs * 20, 20));
        for (int i = first; i < time.Length && time[i] < end; i++)
        {
            if ((i & 0xFFFF) == 0) token.ThrowIfCancellationRequested();
            double from = Math.Max(time[i], start), to = Math.Min(time[i] + _model.SampleWeight[i], end);
            if (to <= from) continue;
            int state = _model.SampleState[i], row = lane[_model.SampleThread[i]];
            int firstBucket = Math.Min(buckets - 1, (int)((from - start) / bucketMs)), lastBucket = Math.Min(buckets - 1, (int)((to - start) / bucketMs));
            for (int bucket = firstBucket; bucket <= lastBucket; bucket++)
            {
                double low = start + bucket * bucketMs;
                float overlap = (float)(Math.Min(to, low + bucketMs) - Math.Max(from, low));
                if (overlap <= 0) continue;
                if (row >= 0) weights[(row * buckets + bucket) * 8 + state] += overlap;
                // In a recording Windows measured, native code on a processor is processor time too.
                if (state == (int)TraceThreadState.Running || (_model.Measured && state == (int)TraceThreadState.Native)) cpu[bucket] += overlap;
            }
        }
        for (int bucket = 0; bucket < buckets; bucket++) cpu[bucket] = (float)(cpu[bucket] / bucketMs);
        var lanes = new List<TraceLane>(shown);
        for (int row = 0; row < shown; row++)
        {
            var thread = _model.Threads[order[row]];
            var states = new byte[buckets];
            var activity = new byte[buckets];
            double active = 0;
            for (int bucket = 0; bucket < buckets; bucket++)
            {
                int offset = (row * buckets + bucket) * 8, best = -1;
                float bestWeight = 0, total = 0;
                for (int state = 0; state < 8; state++)
                {
                    float weight = weights[offset + state];
                    total += weight;
                    if (weight > bestWeight)
                    {
                        bestWeight = weight;
                        best = state;
                    }
                }
                float busy = weights[offset + (int)TraceThreadState.Running] + weights[offset + (int)TraceThreadState.Native];
                active += busy;
                states[bucket] = best < 0 || total < bucketMs * 0.02 ? byte.MaxValue : (byte)best;
                activity[bucket] = (byte)Math.Clamp(Math.Round(busy / bucketMs * 255), 0, 255);
            }
            lanes.Add(new(thread.Id, thread.Name, thread.Kind, states, activity, active));
        }
        return new(start, end, bucketMs, lanes, cpu, Markers(start, end), ClipCounters(start, end), order.Length - shown);
    }

    public TraceEventPage GetEvents(TraceEventQuery query, CancellationToken token)
    {
        var matches = Matching(query, token);
        IEnumerable<int> ordered = query.Sort.ToLowerInvariant() switch
        {
            "duration" => matches.OrderByDescending(i => _model.Events[i].DurationMs).ThenBy(i => i),
            "value" => matches.OrderByDescending(i => _model.Events[i].Value).ThenBy(i => i),
            _ => matches,
        };
        double total = 0;
        foreach (int index in matches) total += _model.Events[index].DurationMs;
        return new(matches.Count, total, [.. ordered.Skip(Math.Max(0, query.Skip)).Take(Math.Clamp(query.Take, 1, 2000)).Select(Row)]);
    }

    public TraceEventGroups GetEventGroups(TraceEventQuery query, CancellationToken token)
    {
        var groups = new Dictionary<(TraceEventKind Kind, string Title), List<int>>();
        foreach (int index in Matching(query, token))
        {
            var record = _model.Events[index];
            if (!groups.TryGetValue((record.Kind, record.Title), out var list)) groups[(record.Kind, record.Title)] = list = [];
            list.Add(index);
        }
        var rows = groups.Select(pair =>
        {
            var durations = pair.Value.Select(i => _model.Events[i].DurationMs).Order().ToArray();
            double total = durations.Sum();
            int longest = pair.Value.MaxBy(i => _model.Events[i].DurationMs);
            return new TraceEventGroup(pair.Key.Title, pair.Key.Kind, durations.Length, total, total / durations.Length, durations[Math.Min(durations.Length - 1, (int)(durations.Length * 0.95))],
                durations[^1], pair.Value.Sum(i => _model.Events[i].Value), longest);
        });
        var ordered = query.Sort.ToLowerInvariant() switch
        {
            "value" => rows.OrderByDescending(g => g.Value).ThenByDescending(g => g.Count),
            "count" => rows.OrderByDescending(g => g.Count).ThenByDescending(g => g.TotalMs),
            _ => rows.OrderByDescending(g => g.TotalMs).ThenByDescending(g => g.Count).ThenByDescending(g => g.Value),
        };
        return new(groups.Count, [.. ordered.Skip(Math.Max(0, query.Skip)).Take(Math.Clamp(query.Take, 1, 2000))]);
    }

    public TraceEventDetails GetEvent(int eventId)
    {
        if (eventId < 0 || eventId >= _model.Events.Length) throw new ArgumentException("The trace has no event " + eventId + ".");
        var record = _model.Events[eventId];
        return new(Row(eventId), Frames(record.Stack), record.Properties);
    }

    private TraceEventRow Row(int index)
    {
        var record = _model.Events[index];
        return new(index, record.Kind, record.TimeMs, record.DurationMs, record.ThreadId, record.Title, record.Detail, record.Stack > 0, record.Value, record.ParentEventId);
    }

    private List<int> Matching(TraceEventQuery query, CancellationToken token)
    {
        double start = Math.Max(0, query.StartMs), end = query.EndMs > 0 ? query.EndMs : double.MaxValue;
        HashSet<int>? threads = query.ThreadIds is { Count: > 0 } ids ? [.. ids] : null;
        var matches = new List<int>();
        for (int i = 0; i < _model.Events.Length; i++)
        {
            if ((i & 0xFFFF) == 0) token.ThrowIfCancellationRequested();
            var record = _model.Events[i];
            if (query.Kind is { } kind && record.Kind != kind) continue;
            // An event belongs to a window it overlaps, so a long span is not lost when its start scrolls out of view.
            if (record.EndMs < start || record.TimeMs >= end) continue;
            if (threads is not null && !threads.Contains(record.ThreadId)) continue;
            if (query.Search is { Length: > 0 } search && !record.Title.Contains(search, StringComparison.OrdinalIgnoreCase) && !record.Detail.Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
            matches.Add(i);
        }
        return matches;
    }

    /// <summary>What a timeline draws on top of its lanes. Allocation samples and compilations are left to the event list: there are too many.</summary>
    private List<TraceMarker> Markers(double start, double end)
    {
        var byKind = new Dictionary<TraceEventKind, List<int>>();
        for (int i = 0; i < _model.Events.Length; i++)
        {
            var record = _model.Events[i];
            if (record.Kind is TraceEventKind.Allocation or TraceEventKind.Jit || record.EndMs < start || record.TimeMs >= end) continue;
            if (!byKind.TryGetValue(record.Kind, out var list)) byKind[record.Kind] = list = [];
            list.Add(i);
        }
        var markers = new List<TraceMarker>();
        foreach (var list in byKind.Values)
        {
            IEnumerable<int> chosen = list.Count <= MaxMarkersPerKind ? list : list.OrderByDescending(i => _model.Events[i].DurationMs).Take(MaxMarkersPerKind);
            foreach (int index in chosen)
            {
                var record = _model.Events[index];
                markers.Add(new(index, record.Kind, record.TimeMs, record.DurationMs, record.ThreadId, record.Title));
            }
        }
        markers.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));
        return markers;
    }

    private List<TraceCounterSeries> ClipCounters(double start, double end)
    {
        var result = new List<TraceCounterSeries>();
        foreach (var series in _model.Counters)
        {
            // One point either side of the window, so a line drawn through it reaches both edges.
            var points = new List<TraceCounterPoint>();
            for (int i = 0; i < series.Points.Count; i++)
            {
                var point = series.Points[i];
                bool inside = point.TimeMs >= start && point.TimeMs <= end;
                bool before = point.TimeMs < start && (i + 1 == series.Points.Count || series.Points[i + 1].TimeMs >= start);
                bool after = point.TimeMs > end && i > 0 && series.Points[i - 1].TimeMs <= end;
                if (inside || before || after) points.Add(point);
            }
            if (points.Count > 0) result.Add(series with { Points = points });
        }
        return result;
    }
}
