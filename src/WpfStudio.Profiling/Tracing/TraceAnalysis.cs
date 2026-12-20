using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Profiling.Tracing;

/// <summary>
/// Answers questions about one trace. Every answer is bounded: the caller asks for a page, a depth or a number of
/// boxes, and the full data stays here.
/// </summary>
internal sealed partial class TraceAnalysis
{
    private const int MaxCachedAggregations = 6;
    private readonly TraceModel _model;
    private readonly StackView _full;
    private readonly Lazy<StackView> _userOnly;
    private readonly LinkedList<(string Key, Aggregation Value)> _aggregations = new();
    private readonly Dictionary<int, int> _threadIndex = [];
    private TraceSummary? _summary;

    public TraceAnalysis(TraceModel model, string sessionId)
    {
        _model = model;
        SessionId = sessionId;
        _full = StackView.Full(model);
        _userOnly = new(() => StackView.UserOnly(model));
        for (int i = 0; i < model.Threads.Length; i++) _threadIndex[model.Threads[i].Id] = i;
    }

    public string SessionId { get; }
    public TraceModel Model => _model;

    public static string Unit(TraceMetric metric) => metric switch { TraceMetric.Allocations => "bytes", TraceMetric.Exceptions => "count", _ => "ms" };

    public TraceCallTree GetCallTree(TraceCallTreeRequest request, CancellationToken token)
    {
        var filter = request.Filter ?? new();
        var aggregation = Aggregate(filter, token);
        var view = aggregation.View;
        if (request.ParentNodeId < 0 || request.ParentNodeId >= view.Count) throw new ArgumentException("The call tree has no node " + request.ParentNodeId + ". Node ids belong to one trace and one 'user code only' setting.");
        int depth = Math.Clamp(request.Depth, 1, 64), maxChildren = Math.Clamp(request.MaxChildren, 1, 500), maxNodes = Math.Clamp(request.MaxNodes, 1, 5000);
        double floor = Math.Max(0, request.MinShare) * aggregation.Total;
        var nodes = new List<TraceCallTreeNode>();
        bool truncated = false;
        void Expand(int parent, int level)
        {
            token.ThrowIfCancellationRequested();
            var children = SortedChildren(aggregation, parent);
            int taken = 0;
            foreach (int child in children)
            {
                // Below the first level only the children that matter are followed, so a deep request stays on the hot paths.
                if (aggregation.Inclusive[child] < floor || taken == maxChildren || nodes.Count >= maxNodes)
                {
                    truncated = true;
                    break;
                }
                taken++;
                nodes.Add(Node(aggregation, child, parent, level));
                if (level + 1 < depth) Expand(child, level + 1);
            }
            if (parent == 0 && aggregation.Self[0] > 0 && level == 0 && nodes.Count < maxNodes)
                nodes.Add(new(-1, 0, -1, 0, filter.UserCodeOnly ? "[framework and runtime code]" : "[no managed stack]", "", aggregation.Self[0], aggregation.Self[0], Share(aggregation.Self[0], aggregation.Total), 0, false));
        }
        Expand(request.ParentNodeId, 0);
        return new(aggregation.Total, Unit(filter.Metric), nodes, truncated);
    }

    public TraceHotSpots GetHotSpots(TraceHotSpotRequest request, CancellationToken token)
    {
        var filter = request.Filter ?? new();
        var aggregation = Aggregate(filter, token);
        var (self, inclusive) = FrameTotals(aggregation, token);
        bool byInclusive = request.Sort.Equals("inclusive", StringComparison.OrdinalIgnoreCase);
        var rows = new List<TraceHotSpot>();
        int methods = 0;
        for (int frame = 0; frame < self.Length; frame++)
        {
            if (inclusive[frame] <= 0) continue;
            methods++;
            var info = _model.Frames[frame];
            if (request.Search is { Length: > 0 } search && !info.Method.Contains(search, StringComparison.OrdinalIgnoreCase) && !info.Module.Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
            rows.Add(new(frame, info.Method, info.Module, self[frame], inclusive[frame], Share(self[frame], aggregation.Total), Share(inclusive[frame], aggregation.Total), info.IsUserCode));
        }
        var ordered = byInclusive ? rows.OrderByDescending(r => r.Inclusive).ThenByDescending(r => r.Self) : rows.OrderByDescending(r => r.Self).ThenByDescending(r => r.Inclusive);
        return new(aggregation.Total, Unit(filter.Metric), methods, [.. ordered.Take(Math.Clamp(request.Take, 1, 2000))]);
    }

    public TraceMethodDetails GetMethod(TraceMethodRequest request, CancellationToken token)
    {
        if (request.FrameId < 0 || request.FrameId >= _model.Frames.Length) throw new ArgumentException("The trace has no method " + request.FrameId + ".");
        var filter = request.Filter ?? new();
        var aggregation = Aggregate(filter, token);
        var view = aggregation.View;
        int target = request.FrameId;
        var callers = new Dictionary<int, double>();
        var callees = new Dictionary<int, double>();
        // inside[n]: the method is on the stack at n. Only its outermost occurrence counts, so recursion is not counted twice.
        var inside = new bool[view.Count];
        double self = 0, inclusive = 0;
        for (int node = 1; node < view.Count; node++)
        {
            int parent = view.Parent[node];
            bool isTarget = view.Frame[node] == target;
            inside[node] = isTarget || inside[parent];
            if (isTarget) self += aggregation.Self[node];
            if (aggregation.Inclusive[node] <= 0) continue;
            if (isTarget && !inside[parent])
            {
                inclusive += aggregation.Inclusive[node];
                int caller = parent == 0 ? -1 : view.Frame[parent];
                callers[caller] = callers.GetValueOrDefault(caller) + aggregation.Inclusive[node];
            }
            else if (!isTarget && parent > 0 && view.Frame[parent] == target)
                callees[view.Frame[node]] = callees.GetValueOrDefault(view.Frame[node]) + aggregation.Inclusive[node];
        }
        token.ThrowIfCancellationRequested();
        var threads = new double[_model.Threads.Length];
        Visit(filter, (thread, stack, weight) =>
        {
            if (inside[view.Map(stack)]) threads[thread] += weight;
        });
        int take = Math.Clamp(request.Take, 1, 200);
        IReadOnlyList<TraceMethodEdge> Edges(Dictionary<int, double> values) => [.. values.OrderByDescending(p => p.Value).Take(take).Select(p => p.Key < 0
            ? new TraceMethodEdge(-1, "[thread start]", "", p.Value, Share(p.Value, inclusive), false)
            : new TraceMethodEdge(p.Key, _model.Frames[p.Key].Method, _model.Frames[p.Key].Module, p.Value, Share(p.Value, inclusive), _model.Frames[p.Key].IsUserCode))];
        var info = _model.Frames[target];
        return new(new(target, info.Method, info.Module, info.IsUserCode), aggregation.Total, Unit(filter.Metric), self, inclusive, Edges(callers), Edges(callees),
            [.. threads.Select((value, index) => new TraceThreadShare(_model.Threads[index].Id, _model.Threads[index].Name, value)).Where(t => t.Value > 0).OrderByDescending(t => t.Value).Take(take)]);
    }

    public TraceFlameGraph GetFlameGraph(TraceFlameRequest request, CancellationToken token)
    {
        var filter = request.Filter ?? new();
        var aggregation = Aggregate(filter, token);
        var view = aggregation.View;
        if (request.RootNodeId < 0 || request.RootNodeId >= view.Count) throw new ArgumentException("The call tree has no node " + request.RootNodeId + ".");
        int root = request.RootNodeId, maxNodes = Math.Clamp(request.MaxNodes, 1, 20_000);
        double total = aggregation.Inclusive[root], floor = Math.Max(Math.Clamp(request.MinShare, 0, 1) * total, double.Epsilon);
        // Every box wide enough to draw. A child is never wider than its parent, so keeping the widest keeps whole paths.
        var candidates = new List<(int Node, int Depth)>();
        var pending = new Stack<(int Node, int Depth)>();
        foreach (int child in view.Children(root)) if (aggregation.Inclusive[child] >= floor) pending.Push((child, 0));
        while (pending.Count > 0)
        {
            var (node, depth) = pending.Pop();
            candidates.Add((node, depth));
            foreach (int child in view.Children(node)) if (aggregation.Inclusive[child] >= floor) pending.Push((child, depth + 1));
        }
        token.ThrowIfCancellationRequested();
        bool truncated = candidates.Count > maxNodes;
        var kept = new HashSet<int>(truncated
            ? candidates.OrderByDescending(c => aggregation.Inclusive[c.Node]).ThenBy(c => c.Depth).Take(maxNodes).Select(c => c.Node)
            : candidates.Select(c => c.Node));
        var nodes = new List<TraceFlameNode>(kept.Count);
        var frames = new Dictionary<int, TraceFrame>();
        int maxDepth = 0;
        void Place(int parent, int depth, double start)
        {
            double offset = start;
            foreach (int child in SortedChildren(aggregation, parent))
            {
                if (!kept.Contains(child)) continue;
                int frame = view.Frame[child];
                nodes.Add(new(child, frame, depth, offset, aggregation.Inclusive[child], aggregation.Self[child]));
                if (!frames.ContainsKey(frame)) frames[frame] = new(frame, _model.Frames[frame].Method, _model.Frames[frame].Module, _model.Frames[frame].IsUserCode);
                maxDepth = Math.Max(maxDepth, depth);
                Place(child, depth + 1, offset);
                offset += aggregation.Inclusive[child];
            }
        }
        Place(root, 0, 0);
        return new(total, Unit(filter.Metric), nodes, [.. frames.Values], nodes.Count == 0 ? 0 : maxDepth + 1, truncated);
    }

    public TraceComparison Compare(TraceAnalysis baseline, TraceCompareRequest request, CancellationToken token)
    {
        var filter = request.Filter ?? new();
        var mine = Aggregate(filter, token);
        var theirs = baseline.Aggregate(filter, token);
        var (self, inclusive) = FrameTotals(mine, token);
        var (baseSelf, baseInclusive) = baseline.FrameTotals(theirs, token);
        var rows = new Dictionary<(string Method, string Module), (double BaseSelf, double Self, double BaseInclusive, double Inclusive, bool User, int? BaseFrame, int? Frame)>();
        for (int frame = 0; frame < inclusive.Length; frame++)
        {
            if (inclusive[frame] <= 0) continue;
            var info = _model.Frames[frame];
            var row = rows.GetValueOrDefault((info.Method, info.Module));
            rows[(info.Method, info.Module)] = (0, row.Self + self[frame], 0, row.Inclusive + inclusive[frame], info.IsUserCode, null, frame);
        }
        for (int frame = 0; frame < baseInclusive.Length; frame++)
        {
            if (baseInclusive[frame] <= 0) continue;
            var info = baseline._model.Frames[frame];
            var row = rows.GetValueOrDefault((info.Method, info.Module));
            rows[(info.Method, info.Module)] = (row.BaseSelf + baseSelf[frame], row.Self, row.BaseInclusive + baseInclusive[frame], row.Inclusive, info.IsUserCode, frame, row.Frame);
        }
        var methods = rows.OrderByDescending(p => Math.Abs(p.Value.Self - p.Value.BaseSelf)).ThenByDescending(p => Math.Abs(p.Value.Inclusive - p.Value.BaseInclusive))
            .Take(Math.Clamp(request.Take, 1, 2000))
            .Select(p => new TraceMethodDelta(p.Key.Method, p.Key.Module, p.Value.BaseSelf, p.Value.Self, p.Value.BaseInclusive, p.Value.Inclusive, p.Value.User, p.Value.BaseFrame, p.Value.Frame));
        return new(theirs.Total, mine.Total, Unit(filter.Metric), baseline._model.DurationMs, _model.DurationMs, [.. methods]);
    }

    /// <summary>Stack frames of a node, innermost first.</summary>
    public IReadOnlyList<TraceFrame> Frames(int stack, int max = 250)
    {
        var frames = new List<TraceFrame>();
        for (int node = stack; node > 0 && frames.Count < max; node = _model.Stacks.Parent(node))
        {
            int frame = _model.Stacks.Frame(node);
            frames.Add(new(frame, _model.Frames[frame].Method, _model.Frames[frame].Module, _model.Frames[frame].IsUserCode));
        }
        return frames;
    }

    private TraceCallTreeNode Node(Aggregation aggregation, int node, int parent, int depth)
    {
        var view = aggregation.View;
        var frame = _model.Frames[view.Frame[node]];
        int children = 0;
        foreach (int child in view.Children(node)) if (aggregation.Inclusive[child] > 0) children++;
        return new(node, parent, view.Frame[node], depth, frame.Method, frame.Module, aggregation.Inclusive[node], aggregation.Self[node],
            Share(aggregation.Inclusive[node], aggregation.Total), children, frame.IsUserCode);
    }

    private static List<int> SortedChildren(Aggregation aggregation, int parent)
    {
        var children = new List<int>();
        foreach (int child in aggregation.View.Children(parent)) if (aggregation.Inclusive[child] > 0) children.Add(child);
        children.Sort((a, b) => aggregation.Inclusive[b].CompareTo(aggregation.Inclusive[a]) is var order and not 0 ? order : a.CompareTo(b));
        return children;
    }

    private static double Share(double value, double total) => total <= 0 ? 0 : value / total;

    /// <summary>Self and inclusive totals per method. A recursive method's inclusive value counts each sample once.</summary>
    private (double[] Self, double[] Inclusive) FrameTotals(Aggregation aggregation, CancellationToken token)
    {
        if (aggregation.FrameSelf is not null) return (aggregation.FrameSelf, aggregation.FrameInclusive!);
        var view = aggregation.View;
        var self = new double[_model.Frames.Length];
        var inclusive = new double[_model.Frames.Length];
        // active[f]: how many frames of the path being walked run method f. Only the outermost one adds to the inclusive total.
        var active = new int[_model.Frames.Length];
        var pending = new Stack<(int Node, bool Leave)>();
        pending.Push((0, false));
        int visited = 0;
        while (pending.Count > 0)
        {
            if ((++visited & 0xFFFF) == 0) token.ThrowIfCancellationRequested();
            var (node, leave) = pending.Pop();
            if (node > 0)
            {
                int frame = view.Frame[node];
                if (leave)
                {
                    active[frame]--;
                    continue;
                }
                self[frame] += aggregation.Self[node];
                if (active[frame]++ == 0) inclusive[frame] += aggregation.Inclusive[node];
                pending.Push((node, true));
            }
            foreach (int child in view.Children(node)) if (aggregation.Inclusive[child] > 0) pending.Push((child, false));
        }
        aggregation.FrameSelf = self;
        aggregation.FrameInclusive = inclusive;
        return (self, inclusive);
    }

    /// <summary>Calls <paramref name="visit"/> with the thread index, stack and weight of everything the filter selects.</summary>
    private void Visit(TraceQueryFilter filter, Action<int, int, double> visit)
    {
        double start = Math.Max(0, filter.StartMs), end = filter.EndMs > 0 ? filter.EndMs : double.MaxValue;
        var threads = ThreadMask(filter.ThreadIds);
        if (filter.Metric == TraceMetric.Time)
        {
            int states = (int)(filter.States == TraceStates.None ? TraceStates.Active : filter.States);
            var time = _model.SampleTime;
            for (int i = LowerBound(time, start); i < time.Length && time[i] < end; i++)
            {
                int thread = _model.SampleThread[i];
                if ((threads is null || threads[thread]) && (states & (1 << _model.SampleState[i])) != 0) visit(thread, _model.SampleStack[i], _model.SampleWeight[i]);
            }
            return;
        }
        var kind = filter.Metric switch { TraceMetric.Allocations => TraceEventKind.Allocation, TraceMetric.Contention => TraceEventKind.Contention, _ => TraceEventKind.Exception };
        foreach (var record in _model.Events)
        {
            if (record.Kind != kind || record.TimeMs < start || record.TimeMs >= end) continue;
            if (!_threadIndex.TryGetValue(record.ThreadId, out int thread))
            {
                if (threads is not null) continue;
                thread = -1;
            }
            else if (threads is not null && !threads[thread]) continue;
            double weight = filter.Metric switch { TraceMetric.Allocations => record.Value, TraceMetric.Contention => record.DurationMs, _ => 1 };
            if (thread >= 0) visit(thread, record.Stack, weight); else visit(0, record.Stack, weight);
        }
    }

    private bool[]? ThreadMask(IReadOnlyList<int>? ids)
    {
        if (ids is null || ids.Count == 0) return null;
        var mask = new bool[_model.Threads.Length];
        foreach (int id in ids) if (_threadIndex.TryGetValue(id, out int index)) mask[index] = true;
        return mask;
    }

    private static int LowerBound(double[] values, double value)
    {
        int low = 0, high = values.Length;
        while (low < high)
        {
            int middle = (low + high) >>> 1;
            if (values[middle] < value) low = middle + 1; else high = middle;
        }
        return low;
    }

    private Aggregation Aggregate(TraceQueryFilter filter, CancellationToken token)
    {
        string key = $"{filter.StartMs:R}|{filter.EndMs:R}|{(int)filter.Metric}|{(int)filter.States}|{filter.UserCodeOnly}|{(filter.ThreadIds is null ? "" : string.Join(',', filter.ThreadIds.Order()))}";
        for (var entry = _aggregations.First; entry is not null; entry = entry.Next)
        {
            if (entry.Value.Key != key) continue;
            _aggregations.Remove(entry);
            _aggregations.AddFirst(entry);
            return entry.Value.Value;
        }
        token.ThrowIfCancellationRequested();
        var view = filter.UserCodeOnly ? _userOnly.Value : _full;
        var self = new double[view.Count];
        Visit(filter, (_, stack, weight) => self[view.Map(stack)] += weight);
        var inclusive = (double[])self.Clone();
        for (int node = inclusive.Length - 1; node > 0; node--) inclusive[view.Parent[node]] += inclusive[node];
        var aggregation = new Aggregation(view, self, inclusive);
        _aggregations.AddFirst((key, aggregation));
        if (_aggregations.Count > MaxCachedAggregations) _aggregations.RemoveLast();
        return aggregation;
    }

    private sealed class Aggregation(StackView view, double[] self, double[] inclusive)
    {
        public StackView View { get; } = view;
        public double[] Self { get; } = self;
        public double[] Inclusive { get; } = inclusive;
        public double Total => Inclusive[0];
        public double[]? FrameSelf { get; set; }
        public double[]? FrameInclusive { get; set; }
    }

    /// <summary>The stack tree a view aggregates over: the recorded one, or one with framework frames folded into their callers.</summary>
    private sealed class StackView
    {
        private readonly int[]? _map;
        private readonly int[] _childStart;
        private readonly int[] _children;

        private StackView(int[] parent, int[] frame, int[]? map)
        {
            Parent = parent;
            Frame = frame;
            _map = map;
            int count = parent.Length;
            _childStart = new int[count + 1];
            for (int node = 1; node < count; node++) _childStart[parent[node] + 1]++;
            for (int node = 0; node < count; node++) _childStart[node + 1] += _childStart[node];
            _children = new int[Math.Max(0, count - 1)];
            var next = (int[])_childStart.Clone();
            for (int node = 1; node < count; node++) _children[next[parent[node]]++] = node;
        }

        public int[] Parent { get; }
        public int[] Frame { get; }
        public int Count => Parent.Length;
        /// <summary>The node of this view a recorded stack belongs to.</summary>
        public int Map(int recordedStack) => _map is null ? recordedStack : _map[recordedStack];
        public ReadOnlySpan<int> Children(int node) => _children.AsSpan(_childStart[node], _childStart[node + 1] - _childStart[node]);

        public static StackView Full(TraceModel model)
        {
            int count = model.Stacks.Count;
            var parent = new int[count];
            var frame = new int[count];
            for (int node = 0; node < count; node++)
            {
                parent[node] = model.Stacks.Parent(node);
                frame[node] = model.Stacks.Frame(node);
            }
            return new(parent, frame, null);
        }

        public static StackView UserOnly(TraceModel model)
        {
            var folded = new StackTable();
            var map = new int[model.Stacks.Count];
            for (int node = 1; node < map.Length; node++)
            {
                int parent = map[model.Stacks.Parent(node)], frame = model.Stacks.Frame(node);
                map[node] = model.Frames[frame].IsUserCode ? folded.Intern(parent, frame) : parent;
            }
            var parents = new int[folded.Count];
            var frames = new int[folded.Count];
            for (int node = 0; node < parents.Length; node++)
            {
                parents[node] = folded.Parent(node);
                frames[node] = folded.Frame(node);
            }
            return new(parents, frames, map);
        }
    }
}
