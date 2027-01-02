namespace WpfStudio.Extensions.Host.Editing.Buffers;

/// <summary>
/// Turns changes that were made one after the other into changes of the first text, so that they can be made all at once.
/// </summary>
internal sealed class TextEdits
{
    private readonly List<TextEdit> _edits = [];

    /// <summary>
    /// The changes of the first text, in order, none of which touch.
    /// </summary>
    public IReadOnlyList<TextEdit> All => _edits;

    /// <summary>
    /// Adds a change of the text as it is after all changes so far.
    /// </summary>
    /// <param name="offset">Where the change begins.</param>
    /// <param name="length">How much text goes.</param>
    /// <param name="text">What comes in its place.</param>
    public void Add(int offset, int length, string text)
    {
        var end = offset + length;
        var first = 0;
        var shift = 0;
        while (first < _edits.Count && _edits[first].Start + shift + _edits[first].Text.Length < offset)
        {
            shift += _edits[first].Growth;
            first++;
        }

        var last = first;
        var shiftAtEnd = shift;
        while (last < _edits.Count && _edits[last].Start + shiftAtEnd <= end)
        {
            shiftAtEnd += _edits[last].Growth;
            last++;
        }

        if (first == last)
        {
            _edits.Insert(first, new TextEdit(offset - shift, length, text));

            return;
        }

        // What earlier changes put in before and after this one stays.
        var before = _edits[first];
        var after = _edits[last - 1];
        var startOfBefore = before.Start + shift;
        var endOfAfter = after.Start + after.Length + shiftAtEnd;
        var head = before.Text[..Math.Max(0, offset - startOfBefore)];
        var tail = after.Text[^Math.Max(0, endOfAfter - end)..];
        var start = Math.Min(before.Start, offset - shift);
        var stop = Math.Max(after.Start + after.Length, end - shiftAtEnd);
        _edits.RemoveRange(first, last - first);
        _edits.Insert(first, new TextEdit(start, stop - start, head + text + tail));
    }

    /// <summary>
    /// Forgets all changes.
    /// </summary>
    public void Clear() => _edits.Clear();
}
