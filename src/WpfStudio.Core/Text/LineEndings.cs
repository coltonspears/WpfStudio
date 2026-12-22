namespace WpfStudio.Core.Text;

/// <summary>Which line break a text uses: one kind throughout, a mix, or none because it is one line.</summary>
public enum LineEndingKind { None, CrLf, Lf, Cr, Mixed }

/// <summary>How many line breaks of each kind a text holds.</summary>
public readonly record struct LineEndingCounts(int CrLf, int Lf, int Cr)
{
    public int Total => CrLf + Lf + Cr;

    public LineEndingKind Kind => ((CrLf > 0 ? 1 : 0) + (Lf > 0 ? 1 : 0) + (Cr > 0 ? 1 : 0)) switch
    {
        0 => LineEndingKind.None,
        > 1 => LineEndingKind.Mixed,
        _ => CrLf > 0 ? LineEndingKind.CrLf : Lf > 0 ? LineEndingKind.Lf : LineEndingKind.Cr,
    };
}

/// <summary>
/// Finds and converts a text's line breaks. Windows files use CRLF, most others LF; a file edited on both can end up with
/// both, which diffs, Git and some tools then show as changes on every line.
/// </summary>
public static class LineEndings
{
    /// <summary>Counts each kind of break in one pass; a CR directly followed by LF is one CRLF.</summary>
    public static LineEndingCounts Count(string text)
    {
        int crlf = 0, lf = 0, cr = 0;
        var span = text.AsSpan();
        var offset = 0;
        while (true)
        {
            var found = span[offset..].IndexOfAny('\r', '\n');
            if (found < 0) break;
            var at = offset + found;
            if (span[at] == '\n')
            {
                lf++;
                offset = at + 1;
            }
            else if (at + 1 < span.Length && span[at + 1] == '\n')
            {
                crlf++;
                offset = at + 2;
            }
            else
            {
                cr++;
                offset = at + 1;
            }
        }
        return new(crlf, lf, cr);
    }

    public static LineEndingKind Detect(string text) => Count(text).Kind;

    /// <summary>The short name the status bar shows: CRLF, LF, CR or Mixed; empty for a text without a break.</summary>
    public static string Label(LineEndingKind kind) => kind switch
    {
        LineEndingKind.CrLf => "CRLF",
        LineEndingKind.Lf => "LF",
        LineEndingKind.Cr => "CR",
        LineEndingKind.Mixed => "Mixed",
        _ => "",
    };

    /// <summary>The characters of a single kind of break; null for <see cref="LineEndingKind.None"/> and <see cref="LineEndingKind.Mixed"/>.</summary>
    public static string? NewLine(LineEndingKind kind) => kind switch
    {
        LineEndingKind.CrLf => "\r\n",
        LineEndingKind.Lf => "\n",
        LineEndingKind.Cr => "\r",
        _ => null,
    };

    /// <summary>
    /// The edits that make every break in <paramref name="text"/> a <paramref name="newLine"/>, in text order, one per break
    /// that differs. Applied together they are one change, so one undo restores the text.
    /// </summary>
    public static IReadOnlyList<TextReplacement> Edits(string text, string newLine)
    {
        if (newLine is not ("\r\n" or "\n" or "\r")) throw new ArgumentException("A line break is CRLF, LF or CR.", nameof(newLine));
        var edits = new List<TextReplacement>();
        var span = text.AsSpan();
        var offset = 0;
        while (true)
        {
            var found = span[offset..].IndexOfAny('\r', '\n');
            if (found < 0) break;
            var at = offset + found;
            var length = span[at] == '\r' && at + 1 < span.Length && span[at + 1] == '\n' ? 2 : 1;
            if (!span.Slice(at, length).SequenceEqual(newLine)) edits.Add(new(at, length, newLine));
            offset = at + length;
        }
        return edits;
    }

    /// <summary><paramref name="text"/> with every break made a <paramref name="newLine"/>.</summary>
    public static string Convert(string text, string newLine) => WhitespaceCleanup.Apply(text, Edits(text, newLine));
}
