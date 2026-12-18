namespace WpfStudio.Core.Debugging.DebugInline;

/// <summary>
/// The values each frame had at its last stops, so a value that changed since the previous stop in the same frame can be marked.
/// A frame is known by <see cref="DebugInlineValues.FrameKey"/>; a stop by a number that grows from one stop to the next. Reading a
/// frame again at the same stop (another frame chosen and then this one again, or the text edited) compares with the same values
/// as the first time, so the marks stay. Used on one thread.
/// </summary>
public sealed class DebugInlineHistory
{
    /// <summary>Frames remembered at most; past this the history starts again, which only drops some marks.</summary>
    public const int MaxFrames = 64;
    // Per frame: its last stop, the values of the stop before (null for none), the values first read at its last stop, and the
    // latest values read at it (which differ from the first after the user changed one).
    private readonly Dictionary<string, (long Stop, IReadOnlyDictionary<string, string>? Previous, IReadOnlyDictionary<string, string> First, IReadOnlyDictionary<string, string> Current)> _frames = new(StringComparer.Ordinal);

    public int Count => _frames.Count;

    /// <summary>
    /// Records <paramref name="values"/> as <paramref name="frameKey"/>'s at <paramref name="stop"/>, and returns what to compare
    /// them with: the values of the frame's previous stop, or null when it was not seen before.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Compare(string frameKey, long stop, IReadOnlyDictionary<string, string> values)
    {
        if (_frames.TryGetValue(frameKey, out var known))
        {
            if (known.Stop == stop) return AtSameStop(frameKey, known.Previous, known.First, values);
            if (stop < known.Stop) return null; // An answer from an older stop that arrived late: nothing to compare.
            _frames[frameKey] = (stop, known.Current, values, values);
            return known.Current;
        }
        if (_frames.Count >= MaxFrames) _frames.Clear();
        _frames[frameKey] = (stop, null, values, values);
        return null;
    }

    /// <summary>
    /// The same stop read again: a value that differs from the one first read at this stop was changed by the user (in the Locals
    /// list, a data tip, a watch or the Immediate window), so it is compared with that and marked; every other value keeps its
    /// comparison with the previous stop. The next stop compares with the values as they are now.
    /// </summary>
    private IReadOnlyDictionary<string, string>? AtSameStop(string frameKey, IReadOnlyDictionary<string, string>? previous, IReadOnlyDictionary<string, string> first, IReadOnlyDictionary<string, string> values)
    {
        var stop = _frames[frameKey].Stop;
        _frames[frameKey] = (stop, previous, first, values);
        Dictionary<string, string>? baseline = null;
        foreach (var (key, value) in values)
            if (first.TryGetValue(key, out var before) && before != value)
                (baseline ??= previous is null ? new(StringComparer.Ordinal) : new(previous, StringComparer.Ordinal))[key] = before;
        return baseline ?? previous;
    }

    /// <summary>Forgets every frame, as when the debugging session ends.</summary>
    public void Clear() => _frames.Clear();
}
