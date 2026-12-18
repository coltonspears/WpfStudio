using System.Text;

namespace WpfStudio.Core.Text.Markdown;

/// <summary>
/// Inline Markdown: backslash escapes, code spans, emphasis and strong emphasis (CommonMark's delimiter rules, with the
/// rule of three), GitHub strikethrough (<c>~~</c>), inline, reference and auto links, bare web addresses, images, entity
/// references and hard line breaks. Raw inline HTML stays text.
/// </summary>
internal sealed class MarkdownInlineParser(IReadOnlyDictionary<string, (string Url, string Title)> definitions)
{
    /// <summary>Past this many emphasis delimiters in one paragraph they are left as text, so a pathological line stays fast.</summary>
    private const int MaximumDelimiters = 2000;
    private int _nesting;

    public List<MarkdownInline> Parse(string text) => Parse(text, allowLinks: true);

    private List<MarkdownInline> Parse(string text, bool allowLinks)
    {
        var nodes = new List<object>();
        var buffer = new StringBuilder();
        var delimiters = 0;
        var position = 0;
        while (position < text.Length)
        {
            var ch = text[position];
            switch (ch)
            {
                case '\\':
                    if (position + 1 < text.Length && text[position + 1] == '\n') { Flush(); nodes.Add(new MarkdownLineBreak()); position = SkipSpaces(text, position + 2); continue; }
                    if (position + 1 < text.Length && IsAsciiPunctuation(text[position + 1])) { buffer.Append(text[position + 1]); position += 2; continue; }
                    break;
                case '`':
                    {
                        var run = Run(text, position, '`');
                        var close = FindBacktickRun(text, position + run, run);
                        if (close < 0) { buffer.Append('`', run); position += run; continue; }
                        Flush();
                        nodes.Add(new MarkdownCode(CodeSpanText(text[(position + run)..close])));
                        position = close + run;
                        continue;
                    }
                case '\n':
                    {
                        var hard = buffer.Length >= 2 && buffer[^1] == ' ' && buffer[^2] == ' ';
                        while (buffer.Length > 0 && buffer[^1] == ' ') buffer.Length--;
                        if (hard) { Flush(); nodes.Add(new MarkdownLineBreak()); }
                        else buffer.Append(' ');
                        position = SkipSpaces(text, position + 1);
                        continue;
                    }
                // Images inside an image's alt text nest by recursion, so only to the parser's nesting limit.
                case '!' when position + 1 < text.Length && text[position + 1] == '[' && _nesting < MarkdownParser.MaximumNesting:
                    if (TryLink(text, position + 1, out var imageEnd, out var alt, out var imageUrl, out var imageTitle))
                    {
                        Flush();
                        nodes.Add(new MarkdownImage(imageUrl, imageTitle, MarkdownDocument.PlainText(Nested(alt))));
                        position = imageEnd;
                        continue;
                    }
                    break;
                case '[' when allowLinks:
                    if (TryLink(text, position, out var linkEnd, out var label, out var url, out var title))
                    {
                        Flush();
                        nodes.Add(new MarkdownLink(url, title, Nested(label)));
                        position = linkEnd;
                        continue;
                    }
                    break;
                case '<' when allowLinks:
                    if (TryAutolink(text, position, out var autoEnd, out var autoUrl, out var autoText))
                    {
                        Flush();
                        nodes.Add(new MarkdownLink(autoUrl, "", [new MarkdownText(autoText)]));
                        position = autoEnd;
                        continue;
                    }
                    break;
                case 'h' or 'w' when allowLinks && (position == 0 || !char.IsLetterOrDigit(text[position - 1])):
                    if (TryBareUrl(text, position, out var bareEnd))
                    {
                        Flush();
                        var address = text[position..bareEnd];
                        nodes.Add(new MarkdownLink(address.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "http://" + address : address, "", [new MarkdownText(address)]));
                        position = bareEnd;
                        continue;
                    }
                    break;
                case '&':
                    if (TryEntity(text, position, out var entityEnd, out var decoded)) { buffer.Append(decoded); position = entityEnd; continue; }
                    break;
                case '*' or '_' or '~':
                    {
                        var run = Run(text, position, ch);
                        if (ch == '~' && run != 2 || delimiters >= MaximumDelimiters) { buffer.Append(ch, run); position += run; continue; }
                        var before = position > 0 ? text[position - 1] : '\n';
                        var after = position + run < text.Length ? text[position + run] : '\n';
                        bool beforeSpace = char.IsWhiteSpace(before), afterSpace = char.IsWhiteSpace(after);
                        bool beforePunctuation = char.IsPunctuation(before) || char.IsSymbol(before), afterPunctuation = char.IsPunctuation(after) || char.IsSymbol(after);
                        var leftFlanking = !afterSpace && (!afterPunctuation || beforeSpace || beforePunctuation);
                        var rightFlanking = !beforeSpace && (!beforePunctuation || afterSpace || afterPunctuation);
                        bool canOpen, canClose;
                        if (ch == '_') { canOpen = leftFlanking && (!rightFlanking || beforePunctuation); canClose = rightFlanking && (!leftFlanking || afterPunctuation); }
                        else { canOpen = leftFlanking; canClose = rightFlanking; }
                        Flush();
                        nodes.Add(new Delimiter(ch, run, canOpen, canClose));
                        delimiters++;
                        position += run;
                        continue;
                    }
            }
            buffer.Append(ch);
            position++;
        }
        Flush();
        ProcessEmphasis(nodes);
        return Finish(nodes);

        void Flush()
        {
            if (buffer.Length == 0) return;
            nodes.Add(new MarkdownText(buffer.ToString()));
            buffer.Clear();
        }
    }

    private List<MarkdownInline> Nested(string text)
    {
        _nesting++;
        try { return Parse(text, allowLinks: false); }
        finally { _nesting--; }
    }

    private sealed class Delimiter(char mark, int count, bool canOpen, bool canClose)
    {
        public char Mark { get; } = mark;
        public int Count { get; set; } = count;
        public int OriginalCount { get; } = count;
        public bool CanOpen { get; } = canOpen;
        public bool CanClose { get; } = canClose;
    }

    /// <summary>Pairs closers with the nearest matching opener, as CommonMark's "process emphasis" does.</summary>
    private static void ProcessEmphasis(List<object> nodes)
    {
        // How deep each span made here nests; spans are not made deeper than the parser's nesting limit, so that showing
        // them, which walks them by recursion, stays shallow.
        var depths = new Dictionary<MarkdownSpan, int>(ReferenceEqualityComparer.Instance);
        for (var closerIndex = 0; closerIndex < nodes.Count; closerIndex++)
        {
            if (nodes[closerIndex] is not Delimiter { CanClose: true } closer) continue;
            var openerIndex = -1;
            for (var index = closerIndex - 1; index >= 0; index--)
            {
                if (nodes[index] is not Delimiter { CanOpen: true } candidate || candidate.Mark != closer.Mark || candidate.Count == 0) continue;
                if (closer.Mark == '~' && candidate.Count != closer.Count) continue;
                // The rule of three: "*foo**bar*" is not strong emphasis around "foo".
                if (closer.Mark != '~' && (candidate.CanClose || closer.CanOpen) && (candidate.OriginalCount + closer.OriginalCount) % 3 == 0
                    && !(candidate.OriginalCount % 3 == 0 && closer.OriginalCount % 3 == 0)) continue;
                openerIndex = index;
                break;
            }
            if (openerIndex < 0) continue;
            var depth = 1;
            for (var index = openerIndex + 1; index < closerIndex; index++)
                if (nodes[index] is MarkdownSpan span && depths.TryGetValue(span, out var spanDepth)) depth = Math.Max(depth, spanDepth + 1);
            if (depth > MarkdownParser.MaximumNesting) continue;
            var opener = (Delimiter)nodes[openerIndex];
            var use = closer.Mark == '~' ? 2 : opener.Count >= 2 && closer.Count >= 2 ? 2 : 1;
            var kind = closer.Mark == '~' ? MarkdownSpanKind.Strikethrough : use == 2 ? MarkdownSpanKind.Strong : MarkdownSpanKind.Emphasis;
            var inner = nodes.GetRange(openerIndex + 1, closerIndex - openerIndex - 1);
            nodes.RemoveRange(openerIndex + 1, inner.Count);
            var made = new MarkdownSpan(kind, Finish(inner));
            depths[made] = depth;
            nodes.Insert(openerIndex + 1, made);
            opener.Count -= use; closer.Count -= use;
            closerIndex = openerIndex + 2;
            if (opener.Count == 0) { nodes.RemoveAt(openerIndex); closerIndex--; }
            if (closer.Count == 0) nodes.RemoveAt(closerIndex);
            // Look at the same position again: either what followed the removed closer, or what is left of it.
            closerIndex--;
        }
    }

    /// <summary>Turns unmatched delimiters back into text and joins neighbouring text.</summary>
    private static List<MarkdownInline> Finish(List<object> nodes)
    {
        var result = new List<MarkdownInline>(nodes.Count);
        var text = new StringBuilder();
        foreach (var node in nodes)
        {
            switch (node)
            {
                case MarkdownText plain: text.Append(plain.Text); continue;
                case Delimiter delimiter: text.Append(delimiter.Mark, delimiter.Count); continue;
            }
            if (text.Length > 0) { result.Add(new MarkdownText(text.ToString())); text.Clear(); }
            result.Add((MarkdownInline)node);
        }
        if (text.Length > 0) result.Add(new MarkdownText(text.ToString()));
        return result;
    }

    // ------------------------------------------------------------------ Links

    private bool TryLink(string text, int open, out int end, out string label, out string url, out string title)
    {
        end = 0; label = url = title = "";
        var close = MatchingBracket(text, open);
        if (close < 0) return false;
        label = text[(open + 1)..close];
        var after = close + 1;
        if (after < text.Length && text[after] == '(' && TryInlineDestination(text, after, out end, out url, out title)) return true;
        // Reference links: [text][label], [label][] and [label].
        string reference;
        if (after < text.Length && text[after] == '[')
        {
            var referenceClose = MatchingBracket(text, after);
            if (referenceClose < 0) return false;
            reference = text[(after + 1)..referenceClose];
            if (reference.Length == 0) reference = label;
            end = referenceClose + 1;
        }
        else { reference = label; end = after; }
        if (!definitions.TryGetValue(MarkdownParser.NormalizeLabel(reference), out var definition)) return false;
        (url, title) = definition;
        return true;
    }

    private static int MatchingBracket(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '\\': i++; break;
                case '`':
                    {
                        var run = Run(text, i, '`');
                        var close = FindBacktickRun(text, i + run, run);
                        i = close < 0 ? i + run - 1 : close + run - 1;
                        break;
                    }
                case '[': depth++; break;
                case ']':
                    depth--;
                    if (depth == 0) return i;
                    break;
            }
        }
        return -1;
    }

    private static bool TryInlineDestination(string text, int open, out int end, out string url, out string title)
    {
        end = 0; url = title = "";
        var i = SkipWhitespace(text, open + 1);
        if (i < text.Length && text[i] == '<')
        {
            var close = text.IndexOf('>', i);
            if (close < 0 || text.AsSpan(i, close - i).IndexOf('\n') >= 0) return false;
            url = text[(i + 1)..close];
            i = close + 1;
        }
        else
        {
            var start = i; var depth = 0;
            while (i < text.Length && !char.IsWhiteSpace(text[i]))
            {
                if (text[i] == '\\' && i + 1 < text.Length) { i += 2; continue; }
                if (text[i] == '(') depth++;
                else if (text[i] == ')') { if (depth == 0) break; depth--; }
                i++;
            }
            url = text[start..i];
        }
        var beforeTitle = i;
        i = SkipWhitespace(text, i);
        if (i < text.Length && i > beforeTitle && text[i] is '"' or '\'' or '(')
        {
            var closing = text[i] == '(' ? ')' : text[i];
            var close = text.IndexOf(closing, i + 1);
            if (close < 0) return false;
            title = Unescape(text[(i + 1)..close]);
            i = SkipWhitespace(text, close + 1);
        }
        if (i >= text.Length || text[i] != ')') return false;
        url = Unescape(url);
        end = i + 1;
        return true;
    }

    private static bool TryAutolink(string text, int open, out int end, out string url, out string shown)
    {
        end = 0; url = shown = "";
        var close = text.IndexOf('>', open + 1);
        if (close < 0) return false;
        var inside = text[(open + 1)..close];
        if (inside.Length == 0 || inside.Any(ch => char.IsWhiteSpace(ch) || ch == '<')) return false;
        var colon = inside.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 2 && colon <= 32 && char.IsAsciiLetter(inside[0]) && inside[..colon].All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '+' or '.' or '-'))
        { url = inside; shown = inside; end = close + 1; return true; }
        var at = inside.IndexOf('@', StringComparison.Ordinal);
        if (at > 0 && inside.IndexOf('.', at) > at + 1 && !inside.EndsWith('.'))
        { url = "mailto:" + inside; shown = inside; end = close + 1; return true; }
        return false;
    }

    /// <summary>GitHub's extended autolinks: a web address in the text is a link without angle brackets.</summary>
    private static bool TryBareUrl(string text, int start, out int end)
    {
        end = start;
        var rest = text.AsSpan(start);
        int prefix;
        if (rest.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) prefix = 8;
        else if (rest.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) prefix = 7;
        else if (rest.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) prefix = 4;
        else return false;
        var i = start + prefix;
        while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != '<') i++;
        // Trailing punctuation ends the sentence, not the address; so does a closing parenthesis without its opener.
        while (i > start + prefix)
        {
            var last = text[i - 1];
            if (last is '?' or '!' or '.' or ',' or ':' or '*' or '_' or '~' or '\'' or '"' or ';') { i--; continue; }
            if (last == ')' && text.AsSpan(start, i - start).Count('(') < text.AsSpan(start, i - start).Count(')')) { i--; continue; }
            break;
        }
        if (i <= start + prefix) return false;
        end = i;
        return true;
    }

    private static bool TryEntity(string text, int start, out int end, out string decoded)
    {
        end = 0; decoded = "";
        var semicolon = text.IndexOf(';', start + 1);
        if (semicolon < 0 || semicolon - start > 33 || semicolon == start + 1) return false;
        var name = text.AsSpan(start + 1, semicolon - start - 1);
        var valid = name[0] == '#'
            ? name.Length > 1 && (name[1] is 'x' or 'X' ? name.Length > 2 && name.Length <= 8 && name[2..].ToString().All(char.IsAsciiHexDigit) : name.Length <= 8 && name[1..].ToString().All(char.IsAsciiDigit))
            : char.IsAsciiLetter(name[0]) && name.ToString().All(char.IsAsciiLetterOrDigit);
        if (!valid) return false;
        var entity = text[start..(semicolon + 1)];
        decoded = System.Net.WebUtility.HtmlDecode(entity);
        // An unknown name decodes to itself: keep it as the text it is.
        if (decoded == entity) return false;
        if (decoded == "\0") decoded = "\uFFFD";
        end = semicolon + 1;
        return true;
    }

    // ------------------------------------------------------------------ Helpers

    internal static string Unescape(string text)
    {
        if (!text.Contains('\\', StringComparison.Ordinal) && !text.Contains('&', StringComparison.Ordinal)) return text;
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length && IsAsciiPunctuation(text[i + 1])) { result.Append(text[++i]); continue; }
            if (text[i] == '&' && TryEntity(text, i, out var end, out var decoded)) { result.Append(decoded); i = end - 1; continue; }
            result.Append(text[i]);
        }
        return result.ToString();
    }

    private static string CodeSpanText(string inner)
    {
        var text = inner.Replace('\n', ' ');
        // One space on each side is padding, so `` ` `` can show a backtick; a span of only spaces keeps them.
        if (text.Length >= 2 && text[0] == ' ' && text[^1] == ' ' && text.Any(ch => ch != ' ')) text = text[1..^1];
        return text;
    }

    private static int FindBacktickRun(string text, int from, int length)
    {
        var i = from;
        while (i < text.Length)
        {
            var next = text.IndexOf('`', i);
            if (next < 0) return -1;
            var run = Run(text, next, '`');
            if (run == length) return next;
            i = next + run;
        }
        return -1;
    }

    private static int Run(string text, int start, char ch)
    {
        var end = start;
        while (end < text.Length && text[end] == ch) end++;
        return end - start;
    }

    private static int SkipSpaces(string text, int position)
    {
        while (position < text.Length && text[position] == ' ') position++;
        return position;
    }

    private static int SkipWhitespace(string text, int position)
    {
        while (position < text.Length && char.IsWhiteSpace(text[position])) position++;
        return position;
    }

    private static bool IsAsciiPunctuation(char ch) => ch is >= '!' and <= '/' or >= ':' and <= '@' or >= '[' and <= '`' or >= '{' and <= '~';
}
