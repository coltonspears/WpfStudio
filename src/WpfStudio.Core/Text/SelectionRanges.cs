namespace WpfStudio.Core.Text;

/// <summary>A stretch of text.</summary>
public readonly record struct TextRange(int Start, int Length)
{
    public int End => Start + Length;
    public bool Contains(TextRange other) => Start <= other.Start && End >= other.End;
}

/// <summary>
/// What "extend selection" grows to, one step after the other. A language offers the pieces of its syntax around the selection;
/// this orders them and adds what any text has: the word, the quoted or bracketed text, the line and the whole document.
/// </summary>
public static class SelectionRanges
{
    // Looking for a bracket's partner further away than this is not worth a pause.
    private const int BracketSearch = 100_000;

    /// <summary>The smallest of the candidates that holds more than the selection does, or null when everything is selected.</summary>
    public static TextRange? Next(string text, int start, int length, IEnumerable<TextRange>? syntax = null)
    {
        start = Math.Clamp(start, 0, text.Length);
        var selection = new TextRange(start, Math.Clamp(length, 0, text.Length - start));
        var offered = syntax?.ToArray() ?? [];
        // Without syntax, brackets and lines are all there is to go by. With it they would only get between its own steps.
        var candidates = offered.Append(Word(text, selection)).Append(new TextRange(0, text.Length)).Concat(offered.Length == 0 ? Surroundings(text, selection) : []);
        return candidates.Where(range => range.Length > selection.Length && range.Start >= 0 && range.End <= text.Length && range.Contains(selection))
            .OrderBy(range => range.Length).Select(range => (TextRange?)range).FirstOrDefault();
    }

    /// <summary>The identifier or number around an offset; empty when the selection is already more than part of one.</summary>
    private static TextRange Word(string text, TextRange selection)
    {
        static bool Part(char c) => char.IsLetterOrDigit(c) || c == '_';
        for (int i = selection.Start; i < selection.End; i++) if (!Part(text[i])) return new(selection.Start, 0);
        int start = selection.Start, end = selection.End;
        while (start > 0 && Part(text[start - 1])) start--;
        while (end < text.Length && Part(text[end])) end++;
        return new(start, end - start);
    }

    private static IEnumerable<TextRange> Surroundings(string text, TextRange selection)
    {
        int lineStart = selection.Start == 0 ? 0 : text.LastIndexOf('\n', selection.Start - 1) + 1;
        int lineEnd = text.IndexOf('\n', selection.End) is >= 0 and var at ? at : text.Length;
        int first = lineStart, last = lineEnd;
        while (first < last && char.IsWhiteSpace(text[first])) first++;
        while (last > first && char.IsWhiteSpace(text[last - 1])) last--;
        if (last > first) yield return new(first, last - first);
        yield return new(lineStart, lineEnd - lineStart);
        // A string on the selection's own line: what is inside its quotes, then the quotes as well.
        if (text.AsSpan(selection.Start, selection.Length).IndexOf('\n') < 0)
        {
            int open = -1;
            for (int i = lineStart; i < selection.Start; i++)
                if (text[i] == '\\' && open >= 0) i++;
                else if (text[i] == '"') open = open < 0 ? i : -1;
            if (open >= 0)
                for (int i = open + 1; i < lineEnd; i++)
                {
                    if (text[i] == '\\')
                    {
                        i++;
                        continue;
                    }
                    if (text[i] != '"') continue;
                    if (i >= selection.End)
                    {
                        yield return new(open + 1, i - open - 1);
                        yield return new(open, i + 1 - open);
                    }
                    break;
                }
        }
        foreach (var range in Brackets(text, selection)) yield return range;
    }

    /// <summary>The bracket pairs around a selection, innermost first: the content of each, then the pair itself.</summary>
    private static IEnumerable<TextRange> Brackets(string text, TextRange selection)
    {
        int start = selection.Start, end = selection.End, steps = 0;
        while (true)
        {
            int depth = 0;
            for (start--; start >= 0 && steps < BracketSearch; start--, steps++)
                if (text[start] is ')' or ']' or '}') depth++;
                else if (text[start] is '(' or '[' or '{' && depth-- == 0) break;
            depth = 0;
            for (; end < text.Length && steps < BracketSearch; end++, steps++)
                if (text[end] is '(' or '[' or '{') depth++;
                else if (text[end] is ')' or ']' or '}' && depth-- == 0) break;
            if (start < 0 || end >= text.Length || steps >= BracketSearch) yield break;
            int first = start + 1, last = end;
            while (first < last && char.IsWhiteSpace(text[first])) first++;
            while (last > first && char.IsWhiteSpace(text[last - 1])) last--;
            yield return new(first, last - first);
            yield return new(start, ++end - start);
        }
    }
}
