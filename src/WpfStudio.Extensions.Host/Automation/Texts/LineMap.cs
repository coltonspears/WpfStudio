namespace WpfStudio.Extensions.Host.Automation.Texts;

/// <summary>
/// The lines of a text, counted as the automation model does: lines and places in a line from 1, and a line end as one character whatever it is made of.
/// </summary>
internal sealed class LineMap
{
    private readonly List<int> _starts = [0];
    private readonly List<int> _ends = [];

    // For each line, how many characters the line ends before it have beyond one each.
    private readonly List<int> _surplus = [0];

    /// <summary>
    /// Finds the lines.
    /// </summary>
    /// <param name="text">The text.</param>
    public LineMap(string text)
    {
        Text = text;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] is not ('\n' or '\r'))
            {
                continue;
            }

            _ends.Add(index);
            var surplus = text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n' ? 1 : 0;
            index += surplus;
            _starts.Add(index + 1);
            _surplus.Add(_surplus.Last() + surplus);
        }

        _ends.Add(text.Length);
    }

    /// <summary>
    /// The text.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// How many lines there are.
    /// </summary>
    public int Count => _starts.Count;

    /// <summary>
    /// The line of a place.
    /// </summary>
    /// <param name="offset">The place in the text, from 0.</param>
    /// <returns>The line, from 1.</returns>
    public int LineOf(int offset)
    {
        var found = _starts.BinarySearch(offset);

        return found >= 0 ? found + 1 : ~found;
    }

    /// <summary>
    /// Where a line begins.
    /// </summary>
    /// <param name="line">The line, from 1.</param>
    /// <returns>The place in the text, from 0.</returns>
    public int StartOf(int line) => _starts[Math.Clamp(line, 1, Count) - 1];

    /// <summary>
    /// Where a line ends, before its line end.
    /// </summary>
    /// <param name="line">The line, from 1.</param>
    /// <returns>The place in the text, from 0.</returns>
    public int EndOf(int line) => _ends[Math.Clamp(line, 1, Count) - 1];

    /// <summary>
    /// The place at a line and column.
    /// </summary>
    /// <param name="line">The line, from 1.</param>
    /// <param name="column">The place in the line, from 1.</param>
    /// <returns>The place in the text, from 0.</returns>
    public int OffsetOf(int line, int column) => Math.Min(StartOf(line) + Math.Max(0, column - 1), EndOf(line));

    /// <summary>
    /// The place counted with each line end as one character.
    /// </summary>
    /// <param name="offset">The place in the text, from 0.</param>
    /// <returns>The place, from 1.</returns>
    public int AbsoluteOf(int offset) => offset + 1 - _surplus[LineOf(offset) - 1];

    /// <summary>
    /// The place in the text for one that counts each line end as one character.
    /// </summary>
    /// <param name="absolute">The place, from 1.</param>
    /// <returns>The place in the text, from 0.</returns>
    public int FromAbsolute(int absolute)
    {
        var (low, high) = (1, Count);
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (AbsoluteOf(StartOf(middle)) <= absolute)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return Math.Clamp(StartOf(low) + absolute - AbsoluteOf(StartOf(low)), 0, Text.Length);
    }
}
