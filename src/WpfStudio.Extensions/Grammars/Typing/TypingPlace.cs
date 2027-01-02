namespace WpfStudio.Extensions.Grammars.Typing;

/// <summary>
/// Where something is typed.
/// </summary>
/// <param name="Text">The file's text.</param>
/// <param name="Caret">The place.</param>
/// <param name="Indent">One step of indentation.</param>
/// <param name="NewLine">The end of a line.</param>
public sealed record TypingPlace(string Text, int Caret, string Indent, string NewLine)
{
    /// <summary>
    /// What the place is in: "string", "comment" or neither.
    /// </summary>
    public string? Within { get; init; }

    /// <summary>
    /// Where the line begins.
    /// </summary>
    public int LineStart => Caret == 0 ? 0 : Text.LastIndexOf('\n', Caret - 1) + 1;

    /// <summary>
    /// The line before the caret.
    /// </summary>
    public string Before => Text[LineStart..Caret];

    /// <summary>
    /// The line after the caret.
    /// </summary>
    public string After
    {
        get
        {
            var length = Text.AsSpan(Caret).IndexOfAny('\r', '\n');

            return length < 0 ? Text[Caret..] : Text.Substring(Caret, length);
        }
    }

    /// <summary>
    /// The line above. Empty for the first one.
    /// </summary>
    public string Previous
    {
        get
        {
            if (LineStart == 0)
            {
                return "";
            }

            var end = LineStart - 1;
            var start = end == 0 ? 0 : Text.LastIndexOf('\n', end - 1) + 1;

            return Text[start..end].TrimEnd('\r');
        }
    }

    /// <summary>
    /// The spaces and tabs that the line begins with, up to the caret.
    /// </summary>
    public string Margin => Before[..^Before.TrimStart(' ', '\t').Length];
}
