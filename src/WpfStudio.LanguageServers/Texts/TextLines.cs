using WpfStudio.LanguageServers.Protocol;

namespace WpfStudio.LanguageServers.Texts;

/// <summary>
/// A text with the places where its lines begin.
/// </summary>
internal sealed class TextLines
{
    private readonly List<int> _starts = [0];

    /// <summary>
    /// Finds the lines.
    /// </summary>
    /// <param name="text">The text.</param>
    public TextLines(string text)
    {
        Text = text;
        for (var at = text.AsSpan().IndexOfAny('\r', '\n'); at >= 0;)
        {
            var next = at + (text[at] == '\r' && at + 1 < text.Length && text[at + 1] == '\n' ? 2 : 1);
            _starts.Add(next);
            var rest = text.AsSpan(next).IndexOfAny('\r', '\n');
            at = rest < 0 ? -1 : next + rest;
        }
    }

    /// <summary>
    /// The text.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Finds the line of a place.
    /// </summary>
    /// <param name="offset">The place.</param>
    public CodePosition PositionAt(int offset)
    {
        var place = Math.Clamp(offset, 0, Text.Length);
        var found = _starts.BinarySearch(place);
        var line = found >= 0 ? found : ~found - 1;

        return new CodePosition(line, Math.Min(place, EndOf(line)) - _starts[line]);
    }

    /// <summary>
    /// Finds the place of a character in a line. A place outside the text becomes the nearest one in it.
    /// </summary>
    /// <param name="position">The line and the character.</param>
    public int OffsetAt(CodePosition position)
    {
        if (position.Line >= _starts.Count)
        {
            return Text.Length;
        }

        // Some servers write the largest number there is for the end of a line.
        var line = Math.Max(0, position.Line);

        return _starts[line] + Math.Clamp(position.Character, 0, EndOf(line) - _starts[line]);
    }

    /// <summary>
    /// Where the text of a line ends, without its line break.
    /// </summary>
    /// <param name="line">The line, from 0.</param>
    public int EndOf(int line)
    {
        if (line >= _starts.Count - 1)
        {
            return Text.Length;
        }

        var end = _starts[line + 1] - 1;

        return end > _starts[line] && Text[end] == '\n' && Text[end - 1] == '\r' ? end - 1 : end;
    }
}
