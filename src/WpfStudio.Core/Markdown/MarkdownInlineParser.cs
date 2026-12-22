using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Markdown;

/// <summary>
/// Reads the text of a block: emphasis, code, links, images, line breaks and the few HTML tags people use in Markdown.
/// Emphasis follows CommonMark's delimiter algorithm, which takes time in proportion to the text whatever the marks.
/// </summary>
internal sealed partial class MarkdownInlineParser(IReadOnlyDictionary<string, (string Target, string Title)> references, CancellationToken cancel)
{
    /// <summary>Emphasis and links nested deeper than this stay as written: what draws them works inwards one level at a time.</summary>
    private const int MaximumDepth = 24;
    /// <summary>How far an address, title or tag is searched for its end. Anything longer is text.</summary>
    private const int MaximumReach = 4096;

    /// <summary>One entry of the text being read: finished content, a run of emphasis marks, or the opening bracket of a link.</summary>
    private sealed class Node
    {
        public MarkdownInline? Content;
        public int Depth;
        public char Mark;
        public int Count, OriginalCount;
        public bool CanOpen, CanClose;
        public Node? Previous, Next;
        /// <summary>The neighbouring runs of marks, so that finding one does not walk over the text between them.</summary>
        public Node? PreviousRun, NextRun;
    }

    private sealed record Bracket(Node Node, Bracket? Previous, Node? RunBefore, bool IsImage, int TextStart)
    {
        public bool HoldsLink { get; set; }
    }

    private sealed record OpenTag(string Name, Node Node, OpenTag? Previous, Node? RunBefore, int Start, string Target, string Title);

    private string _text = "";
    private readonly StringBuilder _plain = new();
    private Node _head = new();
    private Node _tail = new();
    private Node? _lastRun;
    private Bracket? _brackets;
    private OpenTag? _tags;
    private int _openTags;
    private readonly HashSet<int> _unclosedTicks = [];
    private bool _unclosedComment;
    /// <summary>The marks nest too deep. The rest of them stay text, since looking at the same content again for each one could take forever.</summary>
    private bool _isTooDeep;

    public IReadOnlyList<MarkdownInline> Parse(string text)
    {
        cancel.ThrowIfCancellationRequested();
        _text = text;
        _plain.Clear();
        _head = _tail = new();
        _lastRun = null;
        _brackets = null;
        _tags = null;
        _openTags = 0;
        _unclosedTicks.Clear();
        _unclosedComment = _isTooDeep = false;
        for (int index = 0, steps = 1; index < text.Length; steps++)
        {
            if (steps % 256 == 0) cancel.ThrowIfCancellationRequested();
            index = Read(index);
        }
        Flush();
        Emphasize(null);
        return Collect(_head.Next, null).Content;
    }

    private int Read(int index)
    {
        var character = _text[index];
        switch (character)
        {
            case '\\' when index + 1 < _text.Length && (char.IsAsciiLetterOrDigit(_text[index + 1]) || _text[index + 1] > 127 || _text[index + 1] == ' '):
                break;
            case '\\' when index + 1 < _text.Length && _text[index + 1] == '\n':
                Add(new MarkdownLineBreak());
                return index + 2;
            case '\\' when index + 1 < _text.Length:
                _plain.Append(_text[index + 1]);
                return index + 2;
            case '\n':
                var hard = _plain.Length >= 2 && _plain[^1] == ' ' && _plain[^2] == ' ';
                while (_plain.Length > 0 && _plain[^1] == ' ') _plain.Length--;
                if (hard) Add(new MarkdownLineBreak()); else _plain.Append(' ');
                return index + 1;
            case '`':
                return Code(index);
            case '*' or '_' or '~':
                return Run(index);
            case '!' when index + 1 < _text.Length && _text[index + 1] == '[':
                Open(isImage: true, index + 2);
                return index + 2;
            case '[':
                Open(isImage: false, index + 1);
                return index + 1;
            case ']':
                return Close(index);
            case '<':
                return Tag(index);
            case '&' when Entity().Match(_text, index, Math.Min(40, _text.Length - index)) is { Success: true } entity:
                _plain.Append(WebUtility.HtmlDecode(entity.Value));
                return index + entity.Length;
            case 'h' or 'w' when BareAddress(index) is > 0 and var length:
                var address = _text.Substring(index, length);
                Add(new MarkdownLink(character == 'w' ? "https://" + address : address, "", [new MarkdownText(address)]), 1);
                return index + length;
        }
        _plain.Append(character);
        return index + 1;
    }

    // ------------------------------------------------------------------ The list of nodes
    private void Flush()
    {
        if (_plain.Length == 0) return;
        Append(new() { Content = new MarkdownText(_plain.ToString()) });
        _plain.Clear();
    }

    private void Add(MarkdownInline content, int depth = 0)
    {
        Flush();
        Append(new() { Content = content, Depth = depth });
    }

    private void Append(Node node)
    {
        node.Previous = _tail;
        _tail.Next = node;
        _tail = node;
    }

    private void InsertAfter(Node place, Node node)
    {
        node.Previous = place;
        node.Next = place.Next;
        if (place.Next is { } next) next.Previous = node; else _tail = node;
        place.Next = node;
    }

    /// <summary>Takes out everything after <paramref name="from"/> and before <paramref name="to"/>.</summary>
    private void Cut(Node from, Node? to)
    {
        from.Next = to;
        if (to is null) _tail = from; else to.Previous = from;
    }

    private void RemoveRun(Node run)
    {
        if (run.PreviousRun is { } previous) previous.NextRun = run.NextRun;
        if (run.NextRun is { } next) next.PreviousRun = run.PreviousRun; else if (ReferenceEquals(_lastRun, run)) _lastRun = run.PreviousRun;
        run.PreviousRun = run.NextRun = null;
    }

    /// <summary>The content between two nodes, with leftover marks as the text they are and neighbouring text joined.</summary>
    private static (List<MarkdownInline> Content, int Depth) Collect(Node? from, Node? to)
    {
        var content = new List<MarkdownInline>();
        var depth = 0;
        var text = new StringBuilder();
        for (var node = from; node is not null && !ReferenceEquals(node, to); node = node.Next)
        {
            if (node.Count > 0)
            {
                text.Append(node.Mark, node.Count);
                continue;
            }
            if (node.Content is MarkdownText plain)
            {
                text.Append(plain.Text);
                continue;
            }
            if (node.Content is null) continue;
            Finish();
            content.Add(node.Content);
            depth = Math.Max(depth, node.Depth);
        }
        Finish();
        return (content, depth);
        void Finish()
        {
            if (text.Length > 0)
            {
                content.Add(new MarkdownText(text.ToString()));
                text.Clear();
            }
        }
    }

    // ------------------------------------------------------------------ Code
    private int Code(int index)
    {
        var length = RunLength(index);
        if (!_unclosedTicks.Contains(length))
        {
            for (var at = index + length; at < _text.Length;)
            {
                var next = _text.IndexOf('`', at);
                if (next < 0) break;
                var closing = RunLength(next);
                if (closing == length)
                {
                    var code = _text[(index + length)..next].Replace('\n', ' ');
                    // One space on each side is there to set the code apart from its marks.
                    if (code.Length > 2 && code[0] == ' ' && code[^1] == ' ' && code.AsSpan().Trim().Length > 0) code = code[1..^1];
                    Add(new MarkdownCodeSpan(code));
                    return next + length;
                }
                at = next + closing;
            }
            // No run of this length closes anything from here on either, so nobody has to look again.
            _unclosedTicks.Add(length);
        }
        _plain.Append('`', length);
        return index + length;
    }

    private int RunLength(int index)
    {
        var end = index;
        while (end < _text.Length && _text[end] == _text[index]) end++;
        return end - index;
    }

    // ------------------------------------------------------------------ Emphasis
    private int Run(int index)
    {
        var mark = _text[index];
        var length = RunLength(index);
        // Strikethrough is one or two marks; a longer run is a line someone drew.
        if (mark == '~' && length > 2)
        {
            _plain.Append(mark, length);
            return index + length;
        }
        char before = index > 0 ? _text[index - 1] : ' ', after = index + length < _text.Length ? _text[index + length] : ' ';
        bool spaceBefore = char.IsWhiteSpace(before), spaceAfter = char.IsWhiteSpace(after), markBefore = IsPunctuation(before), markAfter = IsPunctuation(after);
        bool left = !spaceAfter && (!markAfter || spaceBefore || markBefore), right = !spaceBefore && (!markBefore || spaceAfter || markAfter);
        Flush();
        var node = new Node
        {
            Mark = mark, Count = length, OriginalCount = length,
            // Within a word an underscore is part of a name: snake_case_name is no emphasis.
            CanOpen = left && (mark != '_' || !right || markBefore), CanClose = right && (mark != '_' || !left || markAfter),
            PreviousRun = _lastRun
        };
        if (_lastRun is not null) _lastRun.NextRun = node;
        _lastRun = node;
        Append(node);
        return index + length;
    }

    private static bool IsPunctuation(char character) => char.IsPunctuation(character) || char.IsSymbol(character);

    /// <summary>Turns pairs of marks after <paramref name="bottom"/> into emphasis, then forgets the runs that are left.</summary>
    private void Emphasize(Node? bottom)
    {
        if (_isTooDeep) return;
        // Where the search for an opening run may stop, by what was searched for: everything below was looked at and did not fit.
        var searched = new Dictionary<(char, bool, int), Node?>();
        var closer = bottom is null ? FirstRun() : bottom.NextRun;
        while (closer is not null)
        {
            if (!closer.CanClose)
            {
                closer = closer.NextRun;
                continue;
            }
            var key = (closer.Mark, closer.CanOpen, closer.OriginalCount % 3);
            var floor = searched.GetValueOrDefault(key, bottom);
            var opener = closer.PreviousRun;
            while (opener is not null && !ReferenceEquals(opener, bottom) && !ReferenceEquals(opener, floor) && !Matches(opener, closer)) opener = opener.PreviousRun;
            if (opener is null || ReferenceEquals(opener, bottom) || ReferenceEquals(opener, floor))
            {
                searched[key] = closer.PreviousRun;
                var next = closer.NextRun;
                if (!closer.CanOpen) RemoveRun(closer);
                closer = next;
                continue;
            }
            for (var between = opener.NextRun; between is not null && !ReferenceEquals(between, closer);)
            {
                var next = between.NextRun;
                RemoveRun(between);
                between = next;
            }
            var (content, depth) = Collect(opener.Next, closer);
            if (depth >= MaximumDepth)
            {
                _isTooDeep = true;
                return;
            }
            var used = opener.Mark == '~' ? opener.Count : opener.Count >= 2 && closer.Count >= 2 ? 2 : 1;
            opener.Count -= used;
            closer.Count -= used;
            Cut(opener, closer);
            var style = opener.Mark == '~' ? MarkdownStyle.Strikethrough : used == 2 ? MarkdownStyle.Bold : MarkdownStyle.Italic;
            InsertAfter(opener, new() { Content = new MarkdownEmphasis(style, content), Depth = depth + 1 });
            if (opener.Count == 0) RemoveRun(opener);
            if (closer.Count == 0)
            {
                var next = closer.NextRun;
                RemoveRun(closer);
                closer = next;
            }
        }
        while (_lastRun is not null && !ReferenceEquals(_lastRun, bottom)) RemoveRun(_lastRun);
        Node? FirstRun()
        {
            var run = _lastRun;
            while (run?.PreviousRun is { } previous) run = previous;
            return run;
        }
    }

    private static bool Matches(Node opener, Node closer) =>
        opener.Mark == closer.Mark && opener.CanOpen
        && (opener.Mark != '~' || opener.Count == closer.Count)
        // "***a** b*" closes in the order it was opened.
        && !((opener.CanClose || closer.CanOpen) && (opener.OriginalCount + closer.OriginalCount) % 3 == 0 && (opener.OriginalCount % 3 != 0 || closer.OriginalCount % 3 != 0));

    // ------------------------------------------------------------------ Links and images
    private void Open(bool isImage, int textStart)
    {
        Flush();
        var node = new Node { Content = new MarkdownText(isImage ? "![" : "[") };
        Append(node);
        _brackets = new(node, _brackets, _lastRun, isImage, textStart);
    }

    private int Close(int index)
    {
        if (_brackets is not { } bracket)
        {
            _plain.Append(']');
            return index + 1;
        }
        _brackets = bracket.Previous;
        // A link holds no other link: the brackets around one are text.
        if (_isTooDeep || (bracket.HoldsLink && !bracket.IsImage) || Destination(index, bracket.TextStart) is not var (target, title, end))
        {
            _plain.Append(']');
            return index + 1;
        }
        Flush();
        Emphasize(bracket.RunBefore);
        var (content, depth) = Collect(bracket.Node.Next, null);
        if (depth >= MaximumDepth)
        {
            _isTooDeep = true;
            _plain.Append(']');
            return index + 1;
        }
        Cut(bracket.Node, null);
        bracket.Node.Content = bracket.IsImage ? new MarkdownImage(target, title, MarkdownDocument.PlainText(content)) : new MarkdownLink(target, title, WithoutLinks(content));
        bracket.Node.Depth = depth + 1;
        // An element that was opened inside the link ended with it.
        while (_tags is { } tag && tag.Start > bracket.TextStart) CloseTagRecord();
        if (!bracket.IsImage) for (var outer = _brackets; outer is { HoldsLink: false }; outer = outer.Previous) outer.HoldsLink = true;
        return end;
    }

    /// <summary>Addresses written out in a link's text are part of that text.</summary>
    private static List<MarkdownInline> WithoutLinks(IReadOnlyList<MarkdownInline> content) => [.. content.SelectMany(IEnumerable<MarkdownInline> (inline) => inline switch
    {
        MarkdownLink link => WithoutLinks(link.Content),
        MarkdownEmphasis emphasis => [emphasis with { Content = WithoutLinks(emphasis.Content) }],
        _ => [inline]
    })];

    /// <summary>Where the link whose text ends at <paramref name="index"/> goes, and where it ends; null when the brackets are only brackets.</summary>
    private (string Target, string Title, int End)? Destination(int index, int textStart)
    {
        var at = index + 1;
        if (at < _text.Length && _text[at] == '(' && Address(at + 1) is { } direct) return direct;
        var label = _text.AsSpan(textStart, index - textStart);
        var end = at;
        if (at < _text.Length && _text[at] == '[' && _text.IndexOf(']', at + 1, Math.Min(MaximumReach, _text.Length - at - 1)) is > 0 and var close)
        {
            if (close > at + 1) label = _text.AsSpan(at + 1, close - at - 1);
            end = close + 1;
        }
        if (label.Length is 0 or > 999 || references.Count == 0 || !references.TryGetValue(Label(label.ToString()), out var reference)) return null;
        return (reference.Target, reference.Title, end);
    }

    /// <summary>"address "title")", as it follows the opening parenthesis.</summary>
    private (string Target, string Title, int End)? Address(int at)
    {
        var limit = Math.Min(_text.Length, at + MaximumReach);
        at = SkipSpace(at, limit);
        var start = at;
        string target;
        if (at < limit && _text[at] == '<')
        {
            while (++at < limit && _text[at] is not ('>' or '<' or '\n')) if (_text[at] == '\\') at++;
            if (at >= limit || _text[at] != '>') return null;
            target = _text[(start + 1)..at++];
        }
        else
        {
            for (var nested = 0; at < limit; at++)
            {
                var character = _text[at];
                if (character == '\\' && at + 1 < limit && char.IsPunctuation(_text[at + 1]))
                {
                    at++;
                    continue;
                }
                if (character <= ' ') break;
                if (character == '(') nested++;
                else if (character == ')' && nested-- == 0) break;
            }
            target = _text[start..Math.Min(at, limit)];
        }
        var spaced = SkipSpace(at, limit);
        var title = "";
        if (spaced > at && spaced < limit && _text[spaced] is '"' or '\'' or '(')
        {
            var closing = _text[spaced] == '(' ? ')' : _text[spaced];
            for (at = spaced + 1; at < limit && _text[at] != closing; at++) if (_text[at] == '\\') at++;
            if (at >= limit) return null;
            title = _text[(spaced + 1)..at];
            spaced = SkipSpace(at + 1, limit);
        }
        return spaced < limit && _text[spaced] == ')' ? (Unescape(target), Unescape(title).Replace('\n', ' '), spaced + 1) : null;
    }

    private int SkipSpace(int at, int limit)
    {
        while (at < limit && _text[at] is ' ' or '\n') at++;
        return Math.Min(at, limit);
    }

    /// <summary>An address written without any marks, from which the punctuation of the sentence around it is taken away. Zero when there is none.</summary>
    private int BareAddress(int index)
    {
        if (index > 0 && (char.IsLetterOrDigit(_text[index - 1]) || _text[index - 1] is '/' or '.' or '@' or '-' or '_')) return 0;
        if (Web().Match(_text, index, Math.Min(MaximumReach, _text.Length - index)) is not { Success: true } match) return 0;
        var length = match.Length;
        while (length > 0)
        {
            var last = _text[index + length - 1];
            if (last is '.' or ',' or ':' or ';' or '!' or '?' or '"' or '\'' or '*' or '_' or '~') length--;
            else if (last == ')' && match.ValueSpan[..length].Count(')') > match.ValueSpan[..length].Count('(')) length--;
            else break;
        }
        return length;
    }

    // ------------------------------------------------------------------ HTML
    /// <summary>
    /// An address in angle brackets, a comment, or a tag. The tags that only style text are honoured, line breaks, images and
    /// links are what they are in Markdown, and every other tag is left out while its content stays.
    /// </summary>
    private int Tag(int index)
    {
        if (_text.AsSpan(index).StartsWith("<!--"))
        {
            var end = _unclosedComment ? -1 : _text.IndexOf("-->", index + 4, StringComparison.Ordinal);
            if (end >= 0) return end + 3;
            _unclosedComment = true;
        }
        var reach = Math.Min(MaximumReach, _text.Length - index);
        if (AngleAddress().Match(_text, index, reach) is { Success: true } address)
        {
            var target = address.Groups[1].Value;
            Add(new MarkdownLink(target.Contains(':', StringComparison.Ordinal) ? target : "mailto:" + target, "", [new MarkdownText(target)]), 1);
            return index + address.Length;
        }
        if (Html().Match(_text, index, reach) is not { Success: true } tag)
        {
            _plain.Append('<');
            return index + 1;
        }
        var name = tag.Groups["name"].Value.ToLowerInvariant();
        if (tag.Groups["close"].Length > 0) CloseTag(name);
        else if (name == "br") Add(new MarkdownLineBreak());
        else if (name == "img")
        {
            if (Attribute(tag.Value, "src") is { Length: > 0 } source) Add(new MarkdownImage(source, Attribute(tag.Value, "title"), Attribute(tag.Value, "alt"), Pixels(Attribute(tag.Value, "width"))));
        }
        else if (tag.Groups["empty"].Length == 0 && (Style(name) is not null || name is "code" or "kbd" or "samp" or "a") && _openTags < MaximumDepth)
        {
            Flush();
            var node = new Node { Content = new MarkdownText("") };
            Append(node);
            _tags = new(name, node, _tags, _lastRun, index, name == "a" ? Attribute(tag.Value, "href") : "", name == "a" ? Attribute(tag.Value, "title") : "");
            _openTags++;
        }
        return index + tag.Length;
    }

    private static MarkdownStyle? Style(string name) => name switch { "b" or "strong" => MarkdownStyle.Bold, "i" or "em" or "cite" or "var" => MarkdownStyle.Italic, "s" or "del" or "strike" => MarkdownStyle.Strikethrough, _ => null };

    private void CloseTagRecord()
    {
        _tags = _tags!.Previous;
        _openTags--;
    }

    private void CloseTag(string name)
    {
        var known = false;
        for (var open = _tags; open is not null && !known; open = open.Previous) known = open.Name == name;
        if (!known) return;
        while (_tags is { } skipped && skipped.Name != name) CloseTagRecord();
        var tag = _tags!;
        CloseTagRecord();
        Flush();
        Emphasize(tag.RunBefore);
        // A bracket opened inside the element cannot be closed outside it.
        while (_brackets is { } bracket && bracket.TextStart > tag.Start) _brackets = bracket.Previous;
        if (_isTooDeep) return;
        var (content, depth) = Collect(tag.Node.Next, null);
        _isTooDeep = depth >= MaximumDepth;
        if (content.Count == 0 || _isTooDeep) return;
        MarkdownInline? wrapped = Style(name) is { } style ? new MarkdownEmphasis(style, content)
            : name != "a" ? new MarkdownCodeSpan(MarkdownDocument.PlainText(content))
            : tag.Target.Length > 0 ? new MarkdownLink(tag.Target, tag.Title, WithoutLinks(content)) : null;
        if (wrapped is null) return;
        Cut(tag.Node, null);
        tag.Node.Content = wrapped;
        tag.Node.Depth = depth + 1;
    }

    private static string Attribute(string tag, string name)
    {
        foreach (Match match in Attributes().Matches(tag))
            if (match.Groups["name"].ValueSpan.Equals(name, StringComparison.OrdinalIgnoreCase)) return WebUtility.HtmlDecode(match.Groups["value"].Value).Trim();
        return "";
    }

    /// <summary>"120" or "120px"; a percentage is of a page that has no width here.</summary>
    private static double? Pixels(string length) =>
        double.TryParse(length.EndsWith("px", StringComparison.OrdinalIgnoreCase) ? length.AsSpan(0, length.Length - 2) : length, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var pixels) && pixels is > 0 and < 10000 ? pixels : null;

    // ------------------------------------------------------------------ Shared with the block parser
    /// <summary>A link's name as names are compared: without extra spaces; the comparer ignores case.</summary>
    public static string Label(string label) => string.Join(' ', label.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Text with its backslash escapes and entities resolved.</summary>
    public static string Unescape(string text) => text.AsSpan().ContainsAny('\\', '&') ? WebUtility.HtmlDecode(Escape().Replace(text, "$1")) : text;

    [GeneratedRegex(@"\G&(?:#[0-9]{1,7}|#[xX][0-9a-fA-F]{1,6}|[A-Za-z][A-Za-z0-9]{1,31});", RegexOptions.CultureInvariant)]
    private static partial Regex Entity();

    [GeneratedRegex(@"\\([!-/:-@\[-`{-~])", RegexOptions.CultureInvariant)]
    private static partial Regex Escape();

    [GeneratedRegex(@"\G(?:https?://|www\.)[^\s<>\[\]`|]+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Web();

    [GeneratedRegex(@"\G<([A-Za-z][A-Za-z0-9+.\-]{1,31}:[^\s<>]*|[\w.!#$%&'*+/=?^`{|}~-]+@[A-Za-z0-9.-]+)>", RegexOptions.CultureInvariant)]
    private static partial Regex AngleAddress();

    [GeneratedRegex("""\G<(?<close>/)?(?<name>[A-Za-z][A-Za-z0-9-]*)(?<attributes>(?:\s+[A-Za-z_:][\w:.-]*(?:\s*=\s*(?:"[^"]*"|'[^']*'|[^\s"'=<>`]+))?)*)\s*(?<empty>/)?>""", RegexOptions.CultureInvariant)]
    private static partial Regex Html();

    [GeneratedRegex("""\s(?<name>[A-Za-z_:][\w:.-]*)\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)'|(?<value>[^\s"'=<>`]+))""", RegexOptions.CultureInvariant)]
    private static partial Regex Attributes();
}
