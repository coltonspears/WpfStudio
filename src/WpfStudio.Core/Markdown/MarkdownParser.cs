using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Markdown;

/// <summary>
/// Reads Markdown as GitHub shows it: CommonMark's blocks with tables, task lists, alerts and strikethrough. It is a
/// preview's parser, so it never fails: whatever is not understood is shown as the text it is. The work is bounded for any
/// input, because a preview parses again after every pause in typing.
/// </summary>
/// <remarks>
/// Blocks are found first and the text in them is read afterwards, since a link may name a definition that comes later.
/// Every block is therefore returned as a function that finishes it.
/// </remarks>
internal sealed partial class MarkdownParser
{
    /// <summary>Quotes and lists nested deeper than this are shown as text. Each level reads its lines again.</summary>
    private const int MaximumDepth = 16;
    private const int MaximumColumns = 64;

    private readonly record struct Line(string Text, int Number)
    {
        public int Indent { get; } = Text.AsSpan().IndexOfAnyExcept(' ') is >= 0 and var indent ? indent : Text.Length;
        public bool IsBlank => Indent == Text.Length;
    }

    private readonly Dictionary<string, (string Target, string Title)> _references = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _anchors = new(StringComparer.Ordinal);
    private readonly MarkdownInlineParser _inlines;
    /// <summary>The document's lines as they are in the file, tabs and all.</summary>
    private readonly string[] _source;
    private readonly CancellationToken _cancel;

    private MarkdownParser(string[] source, CancellationToken cancel)
    {
        _source = source;
        _cancel = cancel;
        _inlines = new(_references, cancel);
    }

    public static MarkdownDocument Parse(string text, CancellationToken cancel)
    {
        // The line breaks an editor counts, and no others: the preview scrolls along by line number.
        var source = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var lines = new List<Line>(source.Length);
        for (var index = 0; index < source.Length; index++) lines.Add(new(ExpandTabs(source[index]), index + 1));
        var parser = new MarkdownParser(source, cancel);
        var found = new List<Func<MarkdownBlock?>>();
        var start = parser.FrontMatter(lines, found);
        parser.Blocks(lines, start, found, 0);

        var blocks = new List<MarkdownBlock>(found.Count);
        foreach (var finish in found) if (finish() is { } block) blocks.Add(block);
        var keys = new string[blocks.Count];
        for (var index = 0; index < keys.Length; index++)
        {
            var end = index + 1 < blocks.Count ? blocks[index + 1].Line - 1 : source.Length;
            keys[index] = string.Join('\n', source, blocks[index].Line - 1, Math.Max(0, end - blocks[index].Line + 1)).TrimEnd();
        }
        return new(blocks, keys, string.Join('\n', parser._references.Select(item => $"{item.Key}\t{item.Value.Target}\t{item.Value.Title}")));
    }

    /// <summary>Tabs stop every four columns. Expanded once, up front, indentation is a count of spaces everywhere else.</summary>
    internal static string ExpandTabs(string line)
    {
        if (!line.Contains('\t', StringComparison.Ordinal)) return line;
        var expanded = new StringBuilder(line.Length + 8);
        foreach (var character in line)
            if (character == '\t') expanded.Append(' ', 4 - expanded.Length % 4); else expanded.Append(character);
        return expanded.ToString();
    }

    /// <summary>
    /// A line of code from a column on, with the tabs it has in the file: a makefile copied off the page is of no use without
    /// them. However deep it is nested, a line is the end of an expanded one, so its length says where in the file it starts.
    /// </summary>
    private string CodeLine(Line line, int from)
    {
        var text = line.Text.Length > from ? line.Text[from..] : "";
        var source = _source[line.Number - 1];
        if (!source.Contains('\t', StringComparison.Ordinal)) return text;
        int start = ExpandTabs(source).Length - text.Length, index = 0, column = 0;
        while (column < start) column += source[index++] == '\t' ? 4 - column % 4 : 1;
        // Of a tab that the indentation ends in the middle of, the rest is spaces.
        return string.Concat(new string(' ', column - start), source.AsSpan(index));
    }

    /// <summary>Settings some tools keep between "---" lines at the top of a file. Read as Markdown they would be a rule and a heading.</summary>
    private int FrontMatter(List<Line> lines, List<Func<MarkdownBlock?>> found)
    {
        if (lines.Count < 3 || lines[0].Text.TrimEnd() != "---" || !FrontMatterEntry().IsMatch(lines[1].Text)) return 0;
        for (var end = 2; end < lines.Count; end++)
            if (lines[end].Text.TrimEnd() is "---" or "...")
            {
                var text = string.Join('\n', lines.Skip(1).Take(end - 1).Select(line => CodeLine(line, 0)));
                found.Add(() => new MarkdownCode(text, "yaml", 1));
                return end + 1;
            }
        return 0;
    }

    private void Blocks(List<Line> lines, int from, List<Func<MarkdownBlock?>> found, int depth)
    {
        for (var index = from; index < lines.Count;)
        {
            _cancel.ThrowIfCancellationRequested();
            var line = lines[index];
            if (line.IsBlank) index++;
            else if (line.Indent >= 4) index = IndentedCode(lines, index, found);
            else if (Fence(line) is { } fence) index = FencedCode(lines, index, fence, found);
            else if (Heading(line) is { } heading)
            {
                var (level, text) = heading;
                AddHeading(found, level, text, line.Number);
                index++;
            }
            else if (IsRule(line))
            {
                found.Add(() => new MarkdownRule(line.Number));
                index++;
            }
            else if (line.Text[line.Indent] == '>' && depth < MaximumDepth) index = Quote(lines, index, found, depth);
            else if (Marker(line) is { } marker && depth < MaximumDepth) index = List(lines, index, marker, found, depth);
            else if (line.Text.AsSpan(line.Indent).StartsWith("<!--")) index = Comment(lines, index, found);
            else if (IsTable(lines, index)) index = Table(lines, index, found);
            else if (Definition(line)) index++;
            else index = Paragraph(lines, index, found, depth);
        }
    }

    private int IndentedCode(List<Line> lines, int index, List<Func<MarkdownBlock?>> found)
    {
        int start = index, end = index;
        for (; index < lines.Count && (lines[index].IsBlank || lines[index].Indent >= 4); index++) if (!lines[index].IsBlank) end = index;
        var text = string.Join('\n', lines.Skip(start).Take(end - start + 1).Select(line => CodeLine(line, 4)));
        found.Add(() => new MarkdownCode(text, "", lines[start].Number));
        return end + 1;
    }

    private static (char Character, int Length, string Language)? Fence(Line line)
    {
        if (line.Indent > 3) return null;
        var text = line.Text.AsSpan(line.Indent);
        if (text.Length < 3 || text[0] is not ('`' or '~')) return null;
        var length = text.IndexOfAnyExcept(text[0]) is >= 0 and var other ? other : text.Length;
        if (length < 3) return null;
        var information = text[length..].Trim().ToString();
        // "```code```" on one line is a code span, not the start of a block.
        if (text[0] == '`' && information.Contains('`', StringComparison.Ordinal)) return null;
        var language = information.Split([' ', ',', '{', ':'], 2)[0].Trim('{', '}', '.');
        return (text[0], length, language);
    }

    private static bool Closes(Line line, char character, int length) =>
        line.Indent <= 3 && line.Text.AsSpan(line.Indent).TrimEnd() is { Length: > 0 } text && text.Length >= length && text.IndexOfAnyExcept(character) < 0;

    private int FencedCode(List<Line> lines, int index, (char Character, int Length, string Language) fence, List<Func<MarkdownBlock?>> found)
    {
        var first = lines[index++];
        var code = new List<string>();
        // The fence's own indentation is not part of the code.
        for (; index < lines.Count && !Closes(lines[index], fence.Character, fence.Length); index++) code.Add(CodeLine(lines[index], Math.Min(first.Indent, lines[index].Indent)));
        found.Add(() => new MarkdownCode(string.Join('\n', code), fence.Language, first.Number));
        return index + 1;
    }

    private static (int Level, string Text)? Heading(Line line)
    {
        if (line.Indent > 3) return null;
        var text = line.Text.AsSpan(line.Indent);
        var level = text.IndexOfAnyExcept('#') is >= 0 and var end ? end : text.Length;
        if (level is < 1 or > 6 || (level < text.Length && text[level] != ' ')) return null;
        text = text[level..].Trim();
        // Closing marks are decoration, but only after a space: "# C#" is a heading about C#.
        var kept = text.TrimEnd('#');
        if (kept.Length == 0 || kept[^1] == ' ') text = kept.TrimEnd();
        return (level, text.ToString());
    }

    private void AddHeading(List<Func<MarkdownBlock?>> found, int level, string text, int number) => found.Add(() =>
    {
        var content = _inlines.Parse(text);
        var anchor = Anchor(MarkdownDocument.PlainText(content));
        var uses = _anchors[anchor] = _anchors.GetValueOrDefault(anchor, -1) + 1;
        return new MarkdownHeading(level, content, uses == 0 ? anchor : $"{anchor}-{uses}", number);
    });

    /// <summary>GitHub's rule: lower case, spaces become hyphens, and punctuation goes.</summary>
    private static string Anchor(string heading)
    {
        var anchor = new StringBuilder(heading.Length);
        foreach (var character in heading.Trim())
            if (char.IsLetterOrDigit(character) || character is '-' or '_') anchor.Append(char.ToLowerInvariant(character));
            else if (character == ' ') anchor.Append('-');
        return anchor.ToString();
    }

    private static bool IsRule(Line line)
    {
        if (line.Indent > 3 || line.IsBlank || line.Text[line.Indent] is not ('-' or '*' or '_')) return false;
        var (mark, count) = (line.Text[line.Indent], 0);
        foreach (var character in line.Text.AsSpan(line.Indent))
            if (character == mark) count++; else if (character != ' ') return false;
        return count >= 3;
    }

    /// <summary>What may start in the middle of a paragraph, ending it without a blank line.</summary>
    private static bool Interrupts(Line line)
    {
        if (line.IsBlank || Fence(line) is not null || Heading(line) is not null || IsRule(line)) return true;
        if (line.Indent > 3) return false;
        if (line.Text[line.Indent] == '>' || line.Text.AsSpan(line.Indent).StartsWith("<!--")) return true;
        // A sentence may wrap before a number. Only a list that starts at one, and has something in it, is taken for a list.
        return Marker(line) is { IsEmpty: false } marker && (!marker.IsOrdered || marker.Start == 1);
    }

    private int Quote(List<Line> lines, int index, List<Func<MarkdownBlock?>> found, int depth)
    {
        var first = lines[index];
        var inside = new List<Line>();
        var fence = default((char Character, int Length)?);
        for (; index < lines.Count; index++)
        {
            var line = lines[index];
            if (!line.IsBlank && line.Indent <= 3 && line.Text[line.Indent] == '>')
            {
                var content = line.Text[(line.Indent + 1)..];
                inside.Add(new(content.StartsWith(' ') ? content[1..] : content, line.Number));
                fence = Follow(fence, inside[^1]);
            }
            // The rest of a wrapped paragraph belongs to the quote even where its mark was left out.
            else if (fence is null && inside.Count > 0 && ContinuesParagraph(inside[^1]) && !Interrupts(line)) inside.Add(new(line.Text.TrimStart(), line.Number));
            else break;
        }
        var alert = "";
        if (inside.Count > 1 && AlertMark().Match(inside[0].Text) is { Success: true } mark)
        {
            alert = mark.Groups[1].Value.ToLowerInvariant();
            inside.RemoveAt(0);
        }
        var children = new List<Func<MarkdownBlock?>>();
        Blocks(inside, 0, children, depth + 1);
        found.Add(() => new MarkdownQuote(alert, Finish(children), first.Number));
        return index;
    }

    /// <summary>Keeps track of a fence across lines, so that nothing in a code block is taken for Markdown.</summary>
    private static (char Character, int Length)? Follow((char Character, int Length)? open, Line line)
    {
        if (open is { } fence) return Closes(line, fence.Character, fence.Length) ? null : open;
        return Fence(line) is { } started ? (started.Character, started.Length) : null;
    }

    private static bool ContinuesParagraph(Line line) => !line.IsBlank && line.Indent < 4 && Heading(line) is null && !IsRule(line) && Fence(line) is null;

    private readonly record struct ListMarker(char Kind, bool IsOrdered, int Start, int ContentColumn, bool IsEmpty);

    /// <summary>A bullet or number, and the column the item's text starts in, which the item's other lines are indented to.</summary>
    private static ListMarker? Marker(Line line)
    {
        if (line.Indent > 3 || line.IsBlank) return null;
        var text = line.Text;
        int at = line.Indent, start = 0;
        bool ordered = char.IsAsciiDigit(text[at]);
        if (ordered)
        {
            while (at < text.Length && char.IsAsciiDigit(text[at]) && at - line.Indent < 9) start = start * 10 + (text[at++] - '0');
            if (at >= text.Length || text[at] is not ('.' or ')')) return null;
        }
        else if (text[at] is not ('-' or '*' or '+')) return null;
        var kind = text[at++];
        if (at < text.Length && text[at] != ' ') return null;
        var content = at;
        while (content < text.Length && text[content] == ' ') content++;
        var isEmpty = content == text.Length;
        // Five spaces or more are one, and code that is indented within the item.
        return new(kind, ordered, start, isEmpty || content - at > 4 ? at + 1 : content, isEmpty);
    }

    private int List(List<Line> lines, int index, ListMarker first, List<Func<MarkdownBlock?>> found, int depth)
    {
        var number = lines[index].Number;
        var items = new List<Func<MarkdownListItem>>();
        bool loose = false, blankBefore = false;
        while (index < lines.Count && Marker(lines[index]) is { } marker && marker.Kind == first.Kind && marker.IsOrdered == first.IsOrdered && !IsRule(lines[index]))
        {
            _cancel.ThrowIfCancellationRequested();
            loose |= blankBefore;
            var start = lines[index];
            var inside = new List<Line> { new(start.Text.Length > marker.ContentColumn ? start.Text[marker.ContentColumn..] : "", start.Number) };
            var fence = Follow(null, inside[0]);
            for (index++; index < lines.Count; index++)
            {
                var line = lines[index];
                if (line.IsBlank)
                {
                    // An item that starts with nothing cannot start with two lines of nothing.
                    if (inside.Count == 1 && marker.IsEmpty) break;
                    inside.Add(new("", line.Number));
                }
                else if (line.Indent >= marker.ContentColumn) inside.Add(new(line.Text[marker.ContentColumn..], line.Number));
                else if (fence is null && ContinuesParagraph(inside[^1]) && !Interrupts(line) && Marker(line) is null)
                {
                    inside.Add(new(line.Text.TrimStart(), line.Number));
                    continue;
                }
                else break;
                fence = Follow(fence, inside[^1]);
            }
            blankBefore = false;
            while (inside.Count > 1 && inside[^1].IsBlank)
            {
                inside.RemoveAt(inside.Count - 1);
                blankBefore = true;
            }

            bool? done = null;
            if (TaskMark().Match(inside[0].Text) is { Success: true } task)
            {
                done = task.Groups[1].Value != " ";
                inside[0] = new(inside[0].Text[task.Length..], inside[0].Number);
            }
            var children = new List<Func<MarkdownBlock?>>();
            Blocks(inside, 0, children, depth + 1);
            items.Add(() => new(done, Finish(children), start.Number));
        }
        found.Add(() =>
        {
            var finished = items.Select(item => item()).ToArray();
            return new MarkdownList(first.IsOrdered, first.Start, loose || finished.Any(item => item.Children.Count(child => child is MarkdownParagraph) > 1), finished, number);
        });
        return index;
    }

    /// <summary>Comments are for whoever reads the source. One that is never closed hides the rest, as it does on GitHub.</summary>
    private static int Comment(List<Line> lines, int index, List<Func<MarkdownBlock?>> found)
    {
        for (var first = true; index < lines.Count; index++, first = false)
        {
            var from = first ? lines[index].Indent + 4 : 0;
            var end = lines[index].Text.IndexOf("-->", from, StringComparison.Ordinal);
            if (end < 0) continue;
            // What follows on the same line is read as a line of its own.
            var rest = lines[index].Text[(end + 3)..];
            if (rest.AsSpan().Trim().Length == 0) return index + 1;
            lines[index] = new(rest.TrimStart(), lines[index].Number);
            return index;
        }
        return index;
    }

    private static bool IsTable(List<Line> lines, int index) =>
        index + 1 < lines.Count && lines[index].Text.Contains('|', StringComparison.Ordinal) && Columns(lines[index + 1]) is { } columns && Cells(lines[index]).Count == columns.Length;

    private static MarkdownAlignment[]? Columns(Line line)
    {
        if (line.Indent > 3 || !TableRule().IsMatch(line.Text)) return null;
        var cells = Cells(line);
        return cells.Count > MaximumColumns ? null : [.. cells.Select(cell => (cell.StartsWith(':'), cell.EndsWith(':')) switch
        {
            (true, true) => MarkdownAlignment.Center, (true, false) => MarkdownAlignment.Left, (false, true) => MarkdownAlignment.Right, _ => MarkdownAlignment.None
        })];
    }

    private static List<string> Cells(Line line)
    {
        var text = line.Text.AsSpan().Trim();
        if (text.StartsWith("|")) text = text[1..];
        if (text.EndsWith("|") && !text.EndsWith("\\|")) text = text[..^1];
        var cells = new List<string>();
        var cell = new StringBuilder();
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\\' && index + 1 < text.Length && text[index + 1] == '|')
            {
                cell.Append('|');
                index++;
            }
            else if (text[index] == '|')
            {
                cells.Add(cell.ToString().Trim());
                cell.Clear();
            }
            else cell.Append(text[index]);
        }
        cells.Add(cell.ToString().Trim());
        return cells;
    }

    private int Table(List<Line> lines, int index, List<Func<MarkdownBlock?>> found)
    {
        var number = lines[index].Number;
        var header = Cells(lines[index]);
        var columns = Columns(lines[index + 1])!;
        var rows = new List<List<string>>();
        for (index += 2; index < lines.Count && !Interrupts(lines[index]); index++) rows.Add(Cells(lines[index]));
        found.Add(() => new MarkdownTable(columns, Row(header), [.. rows.Select(Row)], number));
        return index;
        IReadOnlyList<IReadOnlyList<MarkdownInline>> Row(List<string> cells) => [.. columns.Select((_, column) => column < cells.Count ? _inlines.Parse(cells[column]) : [])];
    }

    /// <summary>"[name]: target "title"", which links elsewhere refer to. It shows nothing itself.</summary>
    private bool Definition(Line line)
    {
        if (line.Text[line.Indent] != '[' || DefinitionLine().Match(line.Text) is not { Success: true } match) return false;
        var label = MarkdownInlineParser.Label(match.Groups["label"].Value);
        // A footnote is written the same way, and is better shown than lost.
        if (label.Length == 0 || label.StartsWith('^')) return false;
        var target = match.Groups["target"].Value;
        if (target.StartsWith('<')) target = target[1..^1];
        // The first definition of a name counts.
        _references.TryAdd(label, (MarkdownInlineParser.Unescape(target), MarkdownInlineParser.Unescape(match.Groups["title"].Value)));
        return true;
    }

    private int Paragraph(List<Line> lines, int index, List<Func<MarkdownBlock?>> found, int depth)
    {
        var first = lines[index];
        var text = new StringBuilder(first.Text.TrimStart());
        for (index++; index < lines.Count; index++)
        {
            var line = lines[index];
            // A line of "=" or "-" makes a heading of the paragraph above it. It is tried before the rule "---" would be.
            if (!line.IsBlank && line.Indent <= 3 && line.Text[line.Indent] is '=' or '-' && Underline().IsMatch(line.Text))
            {
                AddHeading(found, line.Text[line.Indent] == '=' ? 1 : 2, text.ToString().TrimEnd(), first.Number);
                return index + 1;
            }
            if (depth < MaximumDepth ? Interrupts(line) : line.IsBlank) break;
            if (IsTable(lines, index)) break;
            text.Append('\n').Append(line.Text.AsSpan(line.Indent));
        }
        var content = text.ToString().TrimEnd();
        // Tags alone, such as <div align="center">, leave nothing to show.
        found.Add(() => _inlines.Parse(content) is { Count: > 0 } inlines ? new MarkdownParagraph(inlines, first.Number) : null);
        return index;
    }

    private static MarkdownBlock[] Finish(List<Func<MarkdownBlock?>> blocks) => [.. blocks.Select(finish => finish()).OfType<MarkdownBlock>()];

    [GeneratedRegex(@"^[\w-]+\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex FrontMatterEntry();

    [GeneratedRegex(@"^\s*\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AlertMark();

    [GeneratedRegex(@"^\[([ xX])\] +", RegexOptions.CultureInvariant)]
    private static partial Regex TaskMark();

    [GeneratedRegex(@"^ *\|?( *:?-+:? *\|)+( *:?-+:? *)?$", RegexOptions.CultureInvariant)]
    private static partial Regex TableRule();

    [GeneratedRegex(@"^ {0,3}(=+|-+) *$", RegexOptions.CultureInvariant)]
    private static partial Regex Underline();

    [GeneratedRegex("""^ {0,3}\[(?<label>[^\[\]]{1,999})\]: *(?<target><[^<>]*>|[^\s<][^\s]*)(?: +(?:"(?<title>[^"]*)"|'(?<title>[^']*)'|\((?<title>[^()]*)\)))? *$""", RegexOptions.CultureInvariant)]
    private static partial Regex DefinitionLine();
}
