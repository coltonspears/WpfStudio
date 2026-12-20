namespace WpfStudio.Core.Debugging.DebugThreads;

/// <summary>A frame in the merged tree. <paramref name="Depth"/> counts from the bottom of the stack: 0 is the frame the thread started in.</summary>
public sealed record DebugThreadsNodeFrame(DebugThreadsFrame Frame, int Depth);

/// <summary>
/// A run of frames that the same threads share, outermost first, and the places their stacks part below it. A thread whose
/// stack ends inside the run is one of <see cref="Threads"/> but of no child.
/// </summary>
/// <param name="IsCurrentPath">The debugger's current thread runs through this node.</param>
public sealed record DebugThreadsNode(IReadOnlyList<DebugThreadsNodeFrame> Frames, IReadOnlyList<DebugThreadsThread> Threads, IReadOnlyList<DebugThreadsNode> Children, bool IsCurrentPath)
{
    /// <summary>"5 threads", or the thread's name when only one runs here.</summary>
    public string Title => Threads.Count == 1 ? Threads[0].Title : $"{Threads.Count} threads";

    /// <summary>The thread and frame index to select for a click on <paramref name="frame"/>: the current thread when it runs here, else the first.</summary>
    public (int ThreadId, int FrameIndex) Target(DebugThreadsNodeFrame frame, int currentThreadId)
    {
        var thread = Threads.FirstOrDefault(candidate => candidate.Id == currentThreadId) ?? Threads[0];
        return (thread.Id, thread.Frames.Count - 1 - frame.Depth);
    }
}

/// <summary>One line of a node: a frame, or several runtime frames folded into one.</summary>
public sealed record DebugThreadsLine(DebugThreadsNodeFrame? Frame, IReadOnlyList<DebugThreadsNodeFrame> Folded)
{
    public bool IsFolded => Frame is null;
    public string Text => Frame is { } frame ? frame.Frame.Name : $"… {Folded.Count} runtime frames";
}

/// <summary>
/// Parallel stacks as an outline: the threads' stacks merged from the bottom, branching where they part. Frames are the same
/// when their method, file and line are.
/// </summary>
public static class DebugThreadsTree
{
    public static IReadOnlyList<DebugThreadsNode> Build(IEnumerable<DebugThreadsThread> threads, int currentThreadId)
    {
        var roots = new Level();
        foreach (var thread in threads)
        {
            var level = roots;
            var count = thread.Frames.Count;
            for (var depth = 0; depth < count; depth++)
            {
                var frame = thread.Frames[count - 1 - depth];
                var key = DebugThreadsGrouping.FrameKey(frame);
                if (!level.ByKey.TryGetValue(key, out var node))
                {
                    node = new Builder(frame, depth);
                    level.ByKey.Add(key, node);
                    level.Nodes.Add(node);
                }
                node.Threads.Add(thread);
                level = node.Children;
            }
        }
        return Finish(roots, currentThreadId);
    }

    /// <summary>The node's lines. Unless <paramref name="showRuntime"/>, two or more runtime frames in a row become one folded line.</summary>
    public static IReadOnlyList<DebugThreadsLine> Lines(IReadOnlyList<DebugThreadsNodeFrame> frames, bool showRuntime)
    {
        var lines = new List<DebugThreadsLine>(frames.Count);
        for (var index = 0; index < frames.Count;)
        {
            var end = index;
            if (!showRuntime) while (end < frames.Count && DebugThreadsFrameNames.IsRuntimePlumbing(frames[end].Frame)) end++;
            if (end - index >= 2)
            {
                lines.Add(new(null, [.. frames.Skip(index).Take(end - index)]));
                index = end;
            }
            else
            {
                lines.Add(new(frames[index], []));
                index++;
            }
        }
        return lines;
    }

    private static List<DebugThreadsNode> Finish(Level level, int currentThreadId) =>
        [.. level.Nodes.Select((node, order) => (Node: node, Order: order)).OrderByDescending(pair => pair.Node.Threads.Count).ThenBy(pair => pair.Order).Select(pair => Finish(pair.Node, currentThreadId))];

    private static DebugThreadsNode Finish(Builder start, int currentThreadId)
    {
        var frames = new List<DebugThreadsNodeFrame> { new(start.Frame, start.Depth) };
        var node = start;
        // The run goes on while one frame follows and every thread here goes on to it.
        while (node.Children.Nodes.Count == 1 && node.Children.Nodes[0].Threads.Count == node.Threads.Count)
        {
            node = node.Children.Nodes[0];
            frames.Add(new(node.Frame, node.Depth));
        }
        return new(frames, start.Threads, Finish(node.Children, currentThreadId), start.Threads.Any(thread => thread.Id == currentThreadId));
    }

    private sealed class Level
    {
        public Dictionary<string, Builder> ByKey { get; } = new(StringComparer.Ordinal);
        public List<Builder> Nodes { get; } = [];
    }

    private sealed class Builder(DebugThreadsFrame frame, int depth)
    {
        public DebugThreadsFrame Frame { get; } = frame;
        public int Depth { get; } = depth;
        public List<DebugThreadsThread> Threads { get; } = [];
        public Level Children { get; } = new();
    }
}
