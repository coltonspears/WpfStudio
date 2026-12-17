using WpfStudio.Core.Formatting;

namespace WpfStudio.Core.Text;

/// <summary>
/// The parts of a text that saving must leave exactly as they are. <paramref name="Verbatim"/> is content a program reads:
/// string and character literals, disabled preprocessor text, XML attribute values, comments, CDATA, processing
/// instructions and <c>xml:space="preserve"</c> content; not a character in it changes. <paramref name="LineBreaks"/> is
/// text whose line breaks are kept but whose trailing spaces may go, such as a C# block comment.
/// </summary>
public sealed record ProtectedText(IReadOnlyList<TextSpan> Verbatim, IReadOnlyList<TextSpan> LineBreaks)
{
    /// <summary>A text with nothing to protect, such as plain text or JSON, whose strings cannot span a line end.</summary>
    public static ProtectedText None { get; } = new([], []);

    internal bool IsVerbatim(int start, int end) => Overlaps(Verbatim, start, end);
    internal bool KeepsBreak(int start, int end) => Overlaps(Verbatim, start, end) || Overlaps(LineBreaks, start, end);

    // True when [start, end) shares a character with a span; an empty range counts when a span runs across it.
    private static bool Overlaps(IReadOnlyList<TextSpan> spans, int start, int end)
    {
        foreach (var span in spans)
            if (span.Start < Math.Max(end, start + 1) && span.End > start) return true;
        return false;
    }
}

/// <summary>
/// What reading a file for its literals found: the protected parts, or why they are unknown. When they are unknown a save
/// trims nothing and rewrites no line break, because it cannot tell content from layout; it still adds a missing final
/// line break when <paramref name="EndIsSafe"/>, which is true for a file type without a reader and false for a file that
/// did not parse, whose end may lie inside an unfinished literal.
/// </summary>
public sealed record TextProtection(ProtectedText? Spans, string? Unknown, bool EndIsSafe)
{
    public static TextProtection Read(ProtectedText spans) => new(spans, null, true);
    public static TextProtection Unreadable(string reason, bool endIsSafe) => new(null, reason, endIsSafe);
    /// <summary>For plain text: nothing in it is a literal.</summary>
    public static TextProtection Plain { get; } = Read(ProtectedText.None);
}
