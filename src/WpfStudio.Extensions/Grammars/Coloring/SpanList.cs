namespace WpfStudio.Extensions.Grammars.Coloring;

/// <summary>
/// Collects the named parts of a line from left to right.
/// </summary>
/// <param name="length">The line's length without its end.</param>
internal sealed class SpanList(int length)
{
    private readonly List<ScopeSpan> _spans = [];
    private int _end;

    /// <summary>
    /// The parts so far.
    /// </summary>
    public IReadOnlyList<ScopeSpan> Spans => _spans;

    /// <summary>
    /// Names everything up to a place that has no name yet.
    /// </summary>
    /// <param name="end">The place.</param>
    /// <param name="scopes">The names.</param>
    public void AddTo(int end, ScopePath? scopes)
    {
        var stop = Math.Min(end, length);
        if (stop <= _end)
        {
            return;
        }

        if (_spans is [.., var last] && Equals(last.Scopes, scopes))
        {
            _spans[^1] = last with { Length = stop - last.Start };
        }
        else
        {
            _spans.Add(new ScopeSpan(_end, stop - _end, scopes));
        }

        _end = stop;
    }
}
