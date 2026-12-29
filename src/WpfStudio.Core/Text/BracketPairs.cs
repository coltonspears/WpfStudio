namespace WpfStudio.Core.Text;

/// <summary>A bracket that has a partner. <paramref name="Level"/> is 0 for the outermost pair and one more for each pair around it.</summary>
public readonly record struct PairedBracket(int Offset, int Partner, int Level);

/// <summary>
/// The pairs of round, square and curly brackets in a file. Those in strings, characters, comments and directives are text, not
/// brackets, and one without a partner is left out.
/// </summary>
public static class BracketPairs
{
    private static readonly string[] Extensions = [".cs", ".json", ".js", ".ts", ".css"];

    public static bool Supports(string extension) => Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

    /// <summary>Every bracket with a partner, in the order of the text. <paramref name="csharp"/> reads directives and C#'s other kinds of string too.</summary>
    public static IReadOnlyList<PairedBracket> Find(string text, bool csharp = true)
    {
        var pairs = new List<PairedBracket>();
        var open = new List<int>();
        var startsLine = true;
        for (var index = 0; index < text.Length;)
        {
            var character = text[index];
            if (character == '\n')
            {
                startsLine = true;
                index++;
                continue;
            }
            if (char.IsWhiteSpace(character))
            {
                index++;
                continue;
            }
            if (csharp && startsLine && character == '#')
            {
                index = CSharpFolding.LineEnd(text, index);
                continue;
            }
            startsLine = false;
            var next = index + 1 < text.Length ? text[index + 1] : '\0';
            switch (character)
            {
                case '/' when next == '/':
                    index = CSharpFolding.LineEnd(text, index);
                    continue;
                case '/' when next == '*':
                    var close = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    index = close < 0 ? text.Length : close + 2;
                    continue;
                case '"' or '\'':
                    index = CSharpFolding.SkipLiteral(text, index);
                    // An unfinished string ends with its line.
                    startsLine = text[index - 1] == '\n';
                    continue;
                case '@' or '$' when csharp && StringAfterPrefix(text, index) is { } end:
                    index = end;
                    startsLine = text[index - 1] == '\n';
                    continue;
                case '(' or '[' or '{':
                    open.Add(index);
                    break;
                case ')' or ']' or '}':
                    Close(text, index, open, pairs);
                    break;
            }
            index++;
        }
        pairs.Sort((left, right) => left.Offset.CompareTo(right.Offset));
        return pairs;
    }

    /// <summary>The end of the string that the prefix at <paramref name="index"/> ($, @ or both) starts, or null when none follows it.</summary>
    internal static int? StringAfterPrefix(string text, int index)
    {
        var quote = index;
        var verbatim = false;
        while (quote < text.Length && text[quote] is '$' or '@')
        {
            verbatim |= text[quote] == '@';
            quote++;
        }
        if (quote >= text.Length || text[quote] != '"') return null;
        return verbatim ? CSharpFolding.SkipVerbatim(text, quote) : CSharpFolding.SkipLiteral(text, quote);
    }

    // A bracket of another kind left open in between has no partner. A closing one without an opening one leaves the rest as it is.
    private static void Close(string text, int index, List<int> open, List<PairedBracket> pairs)
    {
        var wanted = text[index] switch
        {
            ')' => '(',
            ']' => '[',
            _ => '{'
        };
        var level = open.FindLastIndex(start => text[start] == wanted);
        if (level < 0) return;
        var partner = open[level];
        open.RemoveRange(level, open.Count - level);
        pairs.Add(new(partner, index, level));
        pairs.Add(new(index, partner, level));
    }
}
