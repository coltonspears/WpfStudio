using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Text.Markdown;

/// <summary>
/// Parses Markdown into a <see cref="MarkdownDocument"/>: CommonMark's block structure for headings (ATX and setext),
/// paragraphs, fenced and indented code, block quotes, bullet and ordered lists with nesting, thematic breaks and HTML
/// blocks, plus GitHub's pipe tables and task list items. Link reference definitions are honoured. Anything else is kept as
/// paragraph text. It is a previewer's parser, not a conformance-tested one: unusual nesting may come out differently
/// from GitHub, but no input makes it fail, and it runs in linear time per block.
/// </summary>
public static partial class MarkdownParser
{
    /// <summary>
    /// Quotes and list items nest at most this deep; deeper markers are read as paragraph text. Parsing nests by recursion,
    /// and a stack overflow cannot be caught, so a line of 100,000 '&gt;' must not nest 100,000 times.
    /// </summary>
    public const int MaximumNesting = 32;

    public static MarkdownDocument Parse(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = SplitLines(text);
        var parser = new BlockParser(FindDefinitions(lines), cancellationToken);
        var parsed = parser.ParseBlocks(lines);
        var blocks = new MarkdownBlock[parsed.Count];
        var sources = new string[parsed.Count];
        for (var i = 0; i < parsed.Count; i++)
        {
            blocks[i] = parsed[i].Block;
            var source = new StringBuilder();
            for (var line = parsed[i].First; line < parsed[i].End; line++)
            {
                if (line > parsed[i].First) source.Append('\n');
                source.Append(lines[line].Text);
            }
            sources[i] = source.ToString();
        }
        return new(blocks, sources);
    }

    internal readonly record struct SourceLine(int Number, string Text);

    /// <summary>Splits on CR LF, LF or CR, and turns tabs in the leading white space into spaces at four-column stops.</summary>
    private static List<SourceLine> SplitLines(string text)
    {
        var lines = new List<SourceLine>();
        var start = 0; var number = 1;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] is not ('\n' or '\r')) continue;
            lines.Add(new(number++, ExpandLeadingTabs(text[start..i])));
            if (i < text.Length && text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            start = i + 1;
        }
        // A final newline does not start a line of its own.
        if (lines.Count > 1 && lines[^1].Text.Length == 0 && text.Length > 0 && text[^1] is '\n' or '\r') lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    private static string ExpandLeadingTabs(string line)
    {
        var end = 0;
        while (end < line.Length && line[end] is ' ' or '\t') end++;
        if (line.AsSpan(0, end).IndexOf('\t') < 0) return line;
        var expanded = new StringBuilder();
        foreach (var ch in line.AsSpan(0, end))
        {
            if (ch == ' ') expanded.Append(' ');
            else expanded.Append(' ', 4 - expanded.Length % 4);
        }
        return expanded.Append(line, end, line.Length - end).ToString();
    }

    [GeneratedRegex(@"^ {0,3}\[(?<label>(?:[^\]\\]|\\.){1,999})\]:[ \t]*(?:<(?<url>[^>\n]*)>|(?<url>\S+))(?:[ \t]+(?:""(?<title>[^""]*)""|'(?<title>[^']*)'|\((?<title>[^)]*)\)))?[ \t]*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DefinitionPattern();

    internal static bool IsDefinition(string line) => line.Contains("]:", StringComparison.Ordinal) && DefinitionPattern().IsMatch(line);

    internal static string NormalizeLabel(string label) => string.Join(' ', label.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    /// <summary>
    /// Link reference definitions anywhere outside fenced code, including inside quotes and list items, so a link can use a
    /// definition that comes after it. The first definition of a label wins, as in CommonMark.
    /// </summary>
    private static Dictionary<string, (string Url, string Title)> FindDefinitions(List<SourceLine> lines)
    {
        var definitions = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        char fence = '\0';
        foreach (var line in lines)
        {
            var text = line.Text.TrimStart(' ', '>');
            if (text.StartsWith("```", StringComparison.Ordinal) || text.StartsWith("~~~", StringComparison.Ordinal))
            {
                if (fence == '\0') fence = text[0];
                else if (fence == text[0]) fence = '\0';
                continue;
            }
            if (fence != '\0' || !text.Contains("]:", StringComparison.Ordinal)) continue;
            // List markers in front of a definition are rare; quotes are handled by the trim above.
            Match match;
            try { match = DefinitionPattern().Match(text); }
            catch (RegexMatchTimeoutException) { continue; }
            if (!match.Success) continue;
            var label = NormalizeLabel(match.Groups["label"].Value);
            if (label.Length > 0) definitions.TryAdd(label, (MarkdownInlineParser.Unescape(match.Groups["url"].Value), match.Groups["title"].Value));
        }
        return definitions;
    }

    private sealed class BlockParser(IReadOnlyDictionary<string, (string Url, string Title)> definitions, CancellationToken cancellationToken)
    {
        private readonly MarkdownInlineParser _inlines = new(definitions);
        private readonly Dictionary<string, int> _anchors = new(StringComparer.Ordinal);
        private int _depth;

        public List<(MarkdownBlock Block, int First, int End)> ParseBlocks(IReadOnlyList<SourceLine> lines)
        {
            var blocks = new List<(MarkdownBlock, int, int)>();
            var i = 0;
            while (i < lines.Count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var start = i;
                var block = ParseBlock(lines, ref i);
                if (i == start) i++;
                if (block is not null) blocks.Add((block, start, i));
            }
            return blocks;
        }

        private List<MarkdownBlock> ParseChildren(IReadOnlyList<SourceLine> lines)
        {
            _depth++;
            try { return [.. ParseBlocks(lines).Select(parsed => parsed.Block)]; }
            finally { _depth--; }
        }

        private MarkdownBlock? ParseBlock(IReadOnlyList<SourceLine> lines, ref int i)
        {
            var line = lines[i];
            var text = line.Text;
            if (IsBlank(text)) { i++; return null; }
            var indent = Indent(text);
            if (indent >= 4) return IndentedCode(lines, ref i);
            var rest = text[indent..];
            if (IsFence(rest, out var fenceChar, out var fenceLength, out var info)) return FencedCode(lines, ref i, indent, fenceChar, fenceLength, info);
            if (IsThematicBreak(rest)) { i++; return new MarkdownRule(line.Number); }
            if (IsAtxHeading(rest, out var level, out var headingText)) { i++; return Heading(line.Number, level, headingText); }
            // Past the nesting limit a quote or list marker is paragraph text, which always takes at least its first line.
            var canNest = _depth < MaximumNesting;
            if (canNest && rest[0] == '>') return Quote(lines, ref i);
            if (canNest && ListMarker.TryRead(text, out var marker)) return List(lines, ref i, marker);
            if (IsHtmlStart(rest)) return Html(lines, ref i);
            if (IsTableStart(lines, i, out var alignments)) return Table(lines, ref i, alignments);
            return Paragraph(lines, ref i);
        }

        private MarkdownHeading Heading(int line, int level, string text)
        {
            var content = _inlines.Parse(text);
            var slug = Slug(MarkdownDocument.PlainText(content));
            var anchor = slug;
            if (_anchors.TryGetValue(slug, out var count)) anchor = slug + "-" + count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _anchors[slug] = count + 1;
            return new(line, level, content, anchor);
        }

        private static MarkdownCodeBlock IndentedCode(IReadOnlyList<SourceLine> lines, ref int i)
        {
            var first = lines[i].Number;
            var code = new List<string>();
            while (i < lines.Count && (IsBlank(lines[i].Text) || Indent(lines[i].Text) >= 4))
            {
                code.Add(lines[i].Text.Length >= 4 ? lines[i].Text[4..] : "");
                i++;
            }
            var blankTail = 0;
            while (code.Count > 0 && IsBlank(code[^1])) { code.RemoveAt(code.Count - 1); blankTail++; }
            i -= blankTail;
            return new(first, "", string.Join('\n', code));
        }

        private static MarkdownCodeBlock FencedCode(IReadOnlyList<SourceLine> lines, ref int i, int indent, char fenceChar, int fenceLength, string info)
        {
            var first = lines[i].Number;
            var language = info.Split(' ', 2)[0];
            var code = new List<string>();
            i++;
            // An unterminated fence runs to the end of its container, as CommonMark says.
            while (i < lines.Count)
            {
                var text = lines[i].Text;
                var lineIndent = Indent(text);
                if (lineIndent <= 3 && IsClosingFence(text[lineIndent..], fenceChar, fenceLength)) { i++; break; }
                var strip = Math.Min(indent, lineIndent);
                code.Add(text[strip..]);
                i++;
            }
            return new(first, MarkdownInlineParser.Unescape(language), string.Join('\n', code));
        }

        private MarkdownQuote Quote(IReadOnlyList<SourceLine> lines, ref int i)
        {
            var first = lines[i].Number;
            var inner = new List<SourceLine>();
            var previousIsText = false;
            while (i < lines.Count)
            {
                var text = lines[i].Text;
                var indent = Indent(text);
                if (indent <= 3 && indent < text.Length && text[indent] == '>')
                {
                    var content = text[(indent + 1)..];
                    if (content.StartsWith(' ')) content = content[1..];
                    inner.Add(new(lines[i].Number, content));
                    previousIsText = !IsBlank(content) && !StartsBlock(content);
                    i++;
                    continue;
                }
                // A lazy continuation line: paragraph text that goes on without its '>'.
                if (previousIsText && !IsBlank(text) && !StartsBlock(text)) { inner.Add(lines[i]); i++; continue; }
                break;
            }
            return new(first, ParseChildren(inner));
        }

        private MarkdownList List(IReadOnlyList<SourceLine> lines, ref int i, ListMarker first)
        {
            var items = new List<MarkdownListItem>();
            while (i < lines.Count && ListMarker.TryRead(lines[i].Text, out var marker) && marker.SameListAs(first))
            {
                var number = lines[i].Number;
                var opening = lines[i].Text;
                var content = marker.ContentOffset < opening.Length ? opening[marker.ContentOffset..] : "";
                bool? isChecked = null;
                if (content.Length >= 3 && content[0] == '[' && content[2] == ']' && content[1] is ' ' or 'x' or 'X' && (content.Length == 3 || content[3] == ' '))
                {
                    isChecked = content[1] != ' ';
                    content = content.Length > 4 ? content[4..] : "";
                }
                var inner = new List<SourceLine> { new(number, content) };
                var previousIsText = !IsBlank(content);
                i++;
                while (i < lines.Count)
                {
                    var text = lines[i].Text;
                    if (IsBlank(text)) { inner.Add(new(lines[i].Number, "")); previousIsText = false; i++; continue; }
                    if (Indent(text) >= marker.ContentOffset)
                    {
                        var stripped = text[marker.ContentOffset..];
                        inner.Add(new(lines[i].Number, stripped));
                        previousIsText = !StartsBlock(stripped);
                        i++;
                        continue;
                    }
                    if (previousIsText && !StartsBlock(text) && !IsTableRowAfterParagraph(lines, i)) { inner.Add(new(lines[i].Number, text.TrimStart())); i++; continue; }
                    break;
                }
                // Blank lines after the item belong to neither it nor what follows.
                while (inner.Count > 1 && IsBlank(inner[^1].Text)) inner.RemoveAt(inner.Count - 1);
                items.Add(new(number, isChecked, ParseChildren(inner)));
            }
            return new(items[0].Line, first.IsOrdered, first.Number, items);
        }

        private static MarkdownHtmlBlock Html(IReadOnlyList<SourceLine> lines, ref int i)
        {
            var first = lines[i].Number;
            var html = new List<string>();
            while (i < lines.Count && !IsBlank(lines[i].Text)) { html.Add(lines[i].Text); i++; }
            return new(first, string.Join('\n', html));
        }

        private MarkdownTable Table(IReadOnlyList<SourceLine> lines, ref int i, List<MarkdownAlignment> alignments)
        {
            var first = lines[i].Number;
            var header = Row(lines[i].Text, alignments.Count);
            i += 2;
            var rows = new List<IReadOnlyList<IReadOnlyList<MarkdownInline>>>();
            while (i < lines.Count && !IsBlank(lines[i].Text) && !StartsBlock(lines[i].Text))
            {
                cancellationToken.ThrowIfCancellationRequested();
                rows.Add(Row(lines[i].Text, alignments.Count));
                i++;
            }
            return new(first, alignments, header, rows);
        }

        private List<IReadOnlyList<MarkdownInline>> Row(string text, int columns)
        {
            var cells = SplitCells(text);
            var row = new List<IReadOnlyList<MarkdownInline>>(columns);
            for (var column = 0; column < columns; column++) row.Add(column < cells.Count ? _inlines.Parse(cells[column]) : []);
            return row;
        }

        private MarkdownBlock? Paragraph(IReadOnlyList<SourceLine> lines, ref int i)
        {
            var first = lines[i].Number;
            var text = new List<string> { lines[i].Text.TrimStart() };
            i++;
            while (i < lines.Count)
            {
                var line = lines[i].Text;
                if (IsBlank(line)) break;
                if (Indent(line) <= 3 && IsSetextUnderline(line.Trim(), out var level))
                {
                    // Link reference definitions at the start are not heading text.
                    var heading = WithoutDefinitions(text);
                    if (heading.Count > 0)
                    {
                        i++;
                        return Heading(first + (text.Count - heading.Count), level, string.Join('\n', heading).TrimEnd());
                    }
                }
                if (InterruptsParagraph(lines, i)) break;
                text.Add(line.TrimStart());
                i++;
            }
            var content = WithoutDefinitions(text);
            if (content.Count == 0) return null;
            return new MarkdownParagraph(first + (text.Count - content.Count), _inlines.Parse(string.Join('\n', content).TrimEnd()));
        }

        private static List<string> WithoutDefinitions(List<string> text)
        {
            var skip = 0;
            while (skip < text.Count && IsDefinition(text[skip])) skip++;
            return skip == 0 ? text : text.GetRange(skip, text.Count - skip);
        }

        private static bool InterruptsParagraph(IReadOnlyList<SourceLine> lines, int i)
        {
            var text = lines[i].Text;
            if (Indent(text) >= 4) return false;
            var rest = text.TrimStart();
            if (IsFence(rest, out _, out _, out _) || IsThematicBreak(rest) || IsAtxHeading(rest, out _, out _) || rest[0] == '>') return true;
            // A list interrupts a paragraph only with an item that has text, and an ordered one only when it starts at 1.
            if (ListMarker.TryRead(text, out var marker) && !marker.IsEmpty && (!marker.IsOrdered || marker.Number == 1)) return true;
            return IsTableStart(lines, i, out _);
        }

        private static bool IsTableRowAfterParagraph(IReadOnlyList<SourceLine> lines, int i) => IsTableStart(lines, i, out _);
    }

    // ------------------------------------------------------------------ Line tests

    internal static bool IsBlank(string text)
    {
        foreach (var ch in text) if (ch is not (' ' or '\t')) return false;
        return true;
    }

    internal static int Indent(string text)
    {
        var count = 0;
        while (count < text.Length && text[count] == ' ') count++;
        return count;
    }

    /// <summary>True when a line not indented as code opens a block, so it cannot continue a paragraph lazily.</summary>
    private static bool StartsBlock(string text)
    {
        if (IsBlank(text)) return true;
        var indent = Indent(text);
        if (indent >= 4) return false;
        var rest = text[indent..];
        return IsFence(rest, out _, out _, out _) || IsThematicBreak(rest) || IsAtxHeading(rest, out _, out _) || rest[0] == '>' || ListMarker.TryRead(text, out _) || IsHtmlStart(rest);
    }

    private static bool IsFence(string rest, out char fenceChar, out int length, out string info)
    {
        fenceChar = rest.Length > 0 ? rest[0] : '\0'; length = 0; info = "";
        if (fenceChar is not ('`' or '~')) return false;
        while (length < rest.Length && rest[length] == fenceChar) length++;
        if (length < 3) return false;
        info = rest[length..].Trim();
        // A backtick fence's info string cannot hold a backtick; otherwise the line is inline code.
        return fenceChar != '`' || !info.Contains('`', StringComparison.Ordinal);
    }

    private static bool IsClosingFence(string rest, char fenceChar, int length)
    {
        var count = 0;
        while (count < rest.Length && rest[count] == fenceChar) count++;
        return count >= length && IsBlank(rest[count..]);
    }

    private static bool IsThematicBreak(string rest)
    {
        if (rest.Length == 0 || rest[0] is not ('-' or '*' or '_')) return false;
        var mark = rest[0]; var count = 0;
        foreach (var ch in rest)
        {
            if (ch == mark) count++;
            else if (ch is not (' ' or '\t')) return false;
        }
        return count >= 3;
    }

    private static bool IsAtxHeading(string rest, out int level, out string text)
    {
        level = 0; text = "";
        while (level < rest.Length && rest[level] == '#') level++;
        if (level is 0 or > 6 || (level < rest.Length && rest[level] is not (' ' or '\t'))) return false;
        var content = rest[level..].Trim();
        // An optional closing run of '#' after a space.
        var end = content.Length;
        while (end > 0 && content[end - 1] == '#') end--;
        if (end == 0) content = "";
        else if (end < content.Length && content[end - 1] is ' ' or '\t') content = content[..end].TrimEnd();
        text = content;
        return true;
    }

    private static bool IsSetextUnderline(string trimmed, out int level)
    {
        level = 0;
        if (trimmed.Length == 0 || trimmed[0] is not ('=' or '-')) return false;
        foreach (var ch in trimmed) if (ch != trimmed[0]) return false;
        level = trimmed[0] == '=' ? 1 : 2;
        return true;
    }

    /// <summary>A line that opens raw HTML: a tag, a closing tag, a comment or a declaration. An autolink is not HTML.</summary>
    private static bool IsHtmlStart(string rest)
    {
        if (rest.Length < 2 || rest[0] != '<') return false;
        var next = rest[1];
        if (next is '!' or '?' or '/') return true;
        if (!char.IsAsciiLetter(next)) return false;
        var end = 1;
        while (end < rest.Length && (char.IsAsciiLetterOrDigit(rest[end]) || rest[end] is '+' or '.' or '-')) end++;
        return end >= rest.Length || rest[end] != ':' && rest[end] != '@';
    }

    private static bool IsTableStart(IReadOnlyList<SourceLine> lines, int i, out List<MarkdownAlignment> alignments)
    {
        alignments = [];
        if (i + 1 >= lines.Count || !lines[i].Text.Contains('|', StringComparison.Ordinal) || Indent(lines[i].Text) >= 4) return false;
        if (!IsDelimiterRow(lines[i + 1].Text, out alignments)) return false;
        return SplitCells(lines[i].Text).Count == alignments.Count;
    }

    private static bool IsDelimiterRow(string text, out List<MarkdownAlignment> alignments)
    {
        alignments = [];
        if (Indent(text) >= 4 || !text.Contains('|', StringComparison.Ordinal) && !text.Contains('-', StringComparison.Ordinal)) return false;
        var cells = SplitCells(text);
        if (cells.Count == 0 || (cells.Count == 1 && !text.Contains('|', StringComparison.Ordinal))) return false;
        foreach (var raw in cells)
        {
            var cell = raw.Trim();
            var left = cell.StartsWith(':'); var right = cell.EndsWith(':') && cell.Length > 1;
            var dashes = cell.AsSpan(left ? 1 : 0, cell.Length - (left ? 1 : 0) - (right ? 1 : 0));
            if (dashes.Length == 0) return false;
            foreach (var ch in dashes) if (ch != '-') return false;
            alignments.Add(left && right ? MarkdownAlignment.Center : left ? MarkdownAlignment.Left : right ? MarkdownAlignment.Right : MarkdownAlignment.None);
        }
        return true;
    }

    /// <summary>The cells of a table row: split on pipes that are not escaped and not inside a code span; outer pipes are optional.</summary>
    internal static List<string> SplitCells(string text)
    {
        var line = text.Trim();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var start = line.StartsWith('|') ? 1 : 0;
        var codeTicks = 0;
        for (var i = start; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '\\' && i + 1 < line.Length && line[i + 1] == '|') { cell.Append('|'); i++; continue; }
            if (ch == '`')
            {
                var run = 0;
                while (i + run < line.Length && line[i + run] == '`') run++;
                codeTicks = codeTicks == 0 ? run : codeTicks == run ? 0 : codeTicks;
                cell.Append('`', run); i += run - 1;
                continue;
            }
            if (ch == '|' && codeTicks == 0) { cells.Add(cell.ToString().Trim()); cell.Clear(); continue; }
            cell.Append(ch);
        }
        // An unclosed code span does not hide the pipes after it.
        if (codeTicks != 0 && cells.Count == 0 && cell.ToString().Contains('|', StringComparison.Ordinal))
            return [.. line[start..].TrimEnd('|').Split('|').Select(part => part.Trim())];
        var last = cell.ToString().Trim();
        if (last.Length > 0 || !line.EndsWith('|') || line.Length == 1) cells.Add(last);
        return cells;
    }

    private static string Slug(string text)
    {
        var slug = new StringBuilder(text.Length);
        foreach (var ch in text.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_') slug.Append(ch);
            else if (ch == ' ') slug.Append('-');
        }
        return slug.ToString();
    }

    /// <summary>A list item's marker: where it is, what kind, and the column its content starts at.</summary>
    private readonly record struct ListMarker(bool IsOrdered, char Delimiter, int Number, int ContentOffset, bool IsEmpty)
    {
        public bool SameListAs(ListMarker other) => IsOrdered == other.IsOrdered && Delimiter == other.Delimiter;

        public static bool TryRead(string text, out ListMarker marker)
        {
            marker = default;
            var indent = Indent(text);
            if (indent >= 4 || indent >= text.Length) return false;
            var position = indent;
            var ordered = false; var number = 0; char delimiter;
            if (text[position] is '-' or '+' or '*')
            {
                delimiter = text[position];
                position++;
            }
            else
            {
                var digits = 0;
                while (position < text.Length && char.IsAsciiDigit(text[position]) && digits < 9) { number = number * 10 + (text[position] - '0'); position++; digits++; }
                if (digits == 0 || position >= text.Length || text[position] is not ('.' or ')')) return false;
                delimiter = text[position];
                ordered = true;
                position++;
            }
            if (position < text.Length && text[position] is not (' ' or '\t')) return false;
            if (!ordered && IsThematicBreak(text[indent..])) return false;
            var spaces = 0;
            while (position + spaces < text.Length && text[position + spaces] == ' ') spaces++;
            var empty = position + spaces >= text.Length;
            // One space after the marker when the item is empty or starts with indented code.
            var offset = empty || spaces is 0 or > 4 ? position + 1 : position + spaces;
            marker = new(ordered, delimiter, number, offset, empty);
            return true;
        }
    }
}
