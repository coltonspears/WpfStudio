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
    private readonly Dictionary<string, (long Stop, IReadOnlyDictionary<string, string>? Previous, IReadOnlyDictionary<string, string> Current)> _frames = new(StringComparer.Ordinal);

    public int Count => _frames.Count;

    /// <summary>
    /// Records <paramref name="values"/> as <paramref name="frameKey"/>'s at <paramref name="stop"/>, and returns what to compare
    /// them with: the values of the frame's previous stop, or null when it was not seen before.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Compare(string frameKey, long stop, IReadOnlyDictionary<string, string> values)
    {
        if (_frames.TryGetValue(frameKey, out var known))
        {
            if (known.Stop == stop) return known.Previous;
            if (stop < known.Stop) return null; // An answer from an older stop that arrived late: nothing to compare.
            _frames[frameKey] = (stop, known.Current, values);
            return known.Current;
        }
        if (_frames.Count >= MaxFrames) _frames.Clear();
        _frames[frameKey] = (stop, null, values);
        return null;
    }

    /// <summary>Forgets every frame, as when the debugging session ends.</summary>
    public void Clear() => _frames.Clear();
}
