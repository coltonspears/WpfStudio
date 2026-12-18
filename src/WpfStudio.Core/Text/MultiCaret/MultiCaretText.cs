namespace WpfStudio.Core.Text.MultiCaret;

/// <summary>A line of text: where it starts, where its content ends and how long the line break after it is (0 on the last line).</summary>
public readonly record struct MultiCaretLine(int Number, int Start, int End, int DelimiterLength)
{
    public int Length => End - Start;
    public int EndWithDelimiter => End + DelimiterLength;
}

/// <summary>
/// The text the carets edit, as far as they read it. An editor's document answers each of these without reading the whole
/// file, so that a keystroke at several carets costs in proportion to the carets and not to the size of the file.
/// </summary>
public interface IMultiCaretText
{
    int Length { get; }
    char this[int offset] { get; }
    string Substring(int offset, int length);
    /// <summary>The line an offset is on; the end of the text is on the last line.</summary>
    MultiCaretLine LineAt(int offset);
    /// <summary>The line with this number, counted from 1, or null when there is none.</summary>
    MultiCaretLine? Line(int number);
    /// <summary>Where <paramref name="value"/> first occurs, ordinally, entirely inside <c>[start, start + count)</c>; -1 when nowhere.</summary>
    int IndexOf(string value, int start, int count);
}

/// <summary>A string read as <see cref="IMultiCaretText"/>. Lines are found by scanning, which is fine for tests and short texts.</summary>
public sealed class MultiCaretString(string text) : IMultiCaretText
{
    private int[]? _lineStarts;

    public int Length => text.Length;
    public char this[int offset] => text[offset];
    public string Substring(int offset, int length) => text.Substring(offset, length);
    public int IndexOf(string value, int start, int count) => text.IndexOf(value, start, count, StringComparison.Ordinal);

    public MultiCaretLine LineAt(int offset)
    {
        var starts = LineStarts();
        int index = Array.BinarySearch(starts, Math.Clamp(offset, 0, text.Length));
        if (index < 0) index = ~index - 1;
        return Make(starts, index);
    }

    public MultiCaretLine? Line(int number)
    {
        var starts = LineStarts();
        return number >= 1 && number <= starts.Length ? Make(starts, number - 1) : null;
    }

    private MultiCaretLine Make(int[] starts, int index)
    {
        int start = starts[index];
        if (index + 1 == starts.Length) return new(index + 1, start, text.Length, 0);
        int next = starts[index + 1];
        int delimiter = text[next - 1] == '\n' && next - 2 >= start && text[next - 2] == '\r' ? 2 : 1;
        return new(index + 1, start, next - delimiter, delimiter);
    }

    // \r\n, \n and \r each end a line, as the editor counts them.
    private int[] LineStarts()
    {
        if (_lineStarts is { } known) return known;
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            if (text[i] is '\n' or '\r') starts.Add(i + 1);
        }
        return _lineStarts = [.. starts];
    }
}
