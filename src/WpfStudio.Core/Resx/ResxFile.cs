using System.Text;

namespace WpfStudio.Core.Resx;

/// <summary>A span of the file's text: where it starts and how long it is.</summary>
public readonly record struct TextSpan(int Start, int Length)
{
    public int End => Start + Length;
}

/// <summary>
/// One <c>&lt;data&gt;</c> element of a .resx file, with the places in the text an edit replaces. Spans are offsets into the text
/// the file was read from; <see cref="Value"/> and <see cref="Comment"/> are the decoded text, with line breaks as <c>\n</c>.
/// </summary>
public sealed record ResxEntry
{
    public required string Name { get; init; }
    public required string Value { get; init; }
    public string Comment { get; init; } = "";
    /// <summary>The <c>type</c> attribute, empty for a plain string.</summary>
    public string Type { get; init; } = "";
    public string MimeType { get; init; } = "";
    /// <summary>The whole element, from <c>&lt;data</c> to the end of <c>&lt;/data&gt;</c> or <c>/&gt;</c>.</summary>
    public TextSpan Element { get; init; }
    /// <summary>The start tag up to its closing <c>&gt;</c>, where an attribute is added.</summary>
    public TextSpan StartTag { get; init; }
    /// <summary>The text of the <c>name</c> attribute between its quotes.</summary>
    public TextSpan NameValue { get; init; }
    /// <summary>The <c>&lt;value&gt;</c> element, when there is one.</summary>
    public TextSpan? ValueElement { get; init; }
    /// <summary>What is between <c>&lt;value&gt;</c> and <c>&lt;/value&gt;</c>; null when the element is empty (<c>&lt;value /&gt;</c>) or missing.</summary>
    public TextSpan? ValueContent { get; init; }
    public TextSpan? CommentElement { get; init; }
    public TextSpan? CommentContent { get; init; }
    public bool PreservesSpace { get; init; }
    /// <summary>True for a self-closing <c>&lt;data /&gt;</c>, which has no children to edit.</summary>
    public bool IsEmptyElement { get; init; }

    /// <summary>A string value: no type, or <c>System.String</c>, and no serialized object.</summary>
    public bool IsString => MimeType.Length == 0 && (Type.Length == 0 || TypeName == "System.String") && !IsFileReference;
    /// <summary>A file linked by <c>ResXFileRef</c>: the value is "path;type[;encoding]".</summary>
    public bool IsFileReference => Type.StartsWith("System.Resources.ResXFileRef", StringComparison.Ordinal);

    /// <summary>The full name of the resource's type without its assembly: for a file reference, the type the file is read as.</summary>
    public string TypeName
    {
        get
        {
            if (IsFileReference)
            {
                var parts = Value.Split(';');
                return parts.Length > 1 ? StripAssembly(parts[1]) : "System.Object";
            }
            if (MimeType.Length != 0 && Type.Length == 0) return "System.Object";
            return Type.Length == 0 ? "System.String" : StripAssembly(Type);
        }
    }

    /// <summary>What the table shows in place of a value it does not edit.</summary>
    public string Description => IsFileReference ? $"File {Value.Split(';')[0]} ({TypeName})" : $"{TypeName}" + (MimeType.Length != 0 ? $" ({MimeType})" : "");

    private static string StripAssembly(string type)
    {
        // Generic arguments carry their own assemblies in brackets, so cut at the first comma outside them.
        int depth = 0;
        for (int i = 0; i < type.Length; i++)
        {
            if (type[i] == '[') depth++;
            else if (type[i] == ']') depth--;
            else if (type[i] == ',' && depth == 0) return type[..i].Trim();
        }
        return type.Trim();
    }
}

/// <summary>
/// A .resx file read for editing in place. The reader keeps the offsets of every entry so that an edit replaces only the few
/// characters it changes, and everything else (header, schema, order, indentation, comments, line breaks) stays byte for byte.
/// It reads the subset of XML a .resx uses and gives up with <see cref="FormatException"/> on text that is not well formed.
/// </summary>
public sealed class ResxFile
{
    private ResxFile(string text, IReadOnlyList<ResxEntry> entries, int rootContentEnd, int rootContentStart, string newLine)
    {
        Text = text;
        Entries = entries;
        RootContentEnd = rootContentEnd;
        RootContentStart = rootContentStart;
        NewLine = newLine;
    }

    public string Text { get; }
    public IReadOnlyList<ResxEntry> Entries { get; }
    /// <summary>Where <c>&lt;/root&gt;</c> starts: new entries go before it when there are none yet.</summary>
    public int RootContentEnd { get; }
    /// <summary>Just after the <c>&lt;root&gt;</c> start tag.</summary>
    public int RootContentStart { get; }
    /// <summary>The line break the file uses most, which new lines copy.</summary>
    public string NewLine { get; }

    public ResxEntry? Find(string name) => Entries.FirstOrDefault(entry => entry.Name == name);

    /// <summary>Reads <paramref name="text"/>; throws <see cref="FormatException"/> with a line number when it is not a readable .resx.</summary>
    public static ResxFile Parse(string text)
    {
        var scanner = new Scanner(text);
        var entries = new List<ResxEntry>();
        int rootStart = -1, rootEnd = -1, depth = 0;
        while (scanner.Next() is { } token)
        {
            switch (token.Kind)
            {
                case TokenKind.Start:
                    if (depth == 0)
                    {
                        if (token.Name != "root") throw scanner.Error(token.Start, "The root element is not <root>");
                        if (token.SelfClosing)
                        {
                            rootStart = rootEnd = token.End;
                            break;
                        }
                        rootStart = token.End;
                        depth = 1;
                        break;
                    }
                    if (depth == 1 && token.Name == "data")
                    {
                        entries.Add(ReadData(scanner, token));
                        break;
                    }
                    if (!token.SelfClosing)
                    {
                        scanner.SkipElement(token);
                    }
                    break;
                case TokenKind.End:
                    if (depth == 1 && token.Name == "root")
                    {
                        rootEnd = token.Start;
                        depth = 0;
                    }
                    else throw scanner.Error(token.Start, $"Unexpected </{token.Name}>");
                    break;
            }
        }
        if (rootStart < 0) throw new FormatException("The file has no <root> element.");
        if (rootEnd < 0) throw new FormatException("The <root> element is not closed.");
        return new ResxFile(text, entries, rootEnd, rootStart, DetectNewLine(text));
    }

    /// <summary>Like <see cref="Parse"/>, but null instead of an exception, with the reason.</summary>
    public static ResxFile? TryParse(string text, out string? error)
    {
        try
        {
            error = null;
            return Parse(text);
        }
        catch (FormatException ex)
        {
            error = ex.Message;
            return null;
        }
    }

    private static ResxEntry ReadData(Scanner scanner, Token start)
    {
        var name = start.Attribute("name") ?? throw scanner.Error(start.Start, "A <data> element has no name");
        var nameSpan = start.AttributeSpan("name")!.Value;
        var type = start.Attribute("type") ?? "";
        var mime = start.Attribute("mimetype") ?? "";
        bool preserve = start.Attribute("xml:space") == "preserve";
        var startTag = new TextSpan(start.Start, start.End - start.Start);
        if (start.SelfClosing)
            return new ResxEntry { Name = name, Value = "", Type = type, MimeType = mime, Element = startTag, StartTag = startTag, NameValue = nameSpan, PreservesSpace = preserve, IsEmptyElement = true };
        string value = "", comment = "";
        TextSpan? valueElement = null, valueContent = null, commentElement = null, commentContent = null;
        while (scanner.Next() is { } token)
        {
            if (token.Kind == TokenKind.End)
            {
                if (token.Name != "data") throw scanner.Error(token.Start, $"Unexpected </{token.Name}> in <data name=\"{name}\">");
                return new ResxEntry
                {
                    Name = name, Value = value, Comment = comment, Type = type, MimeType = mime,
                    Element = new(start.Start, token.End - start.Start), StartTag = startTag, NameValue = nameSpan,
                    ValueElement = valueElement, ValueContent = valueContent, CommentElement = commentElement, CommentContent = commentContent,
                    PreservesSpace = preserve
                };
            }
            if (token.Kind != TokenKind.Start) continue;
            if (token.Name is "value" or "comment")
            {
                TextSpan element, content;
                string decoded;
                if (token.SelfClosing)
                {
                    element = new(token.Start, token.End - token.Start);
                    content = new(token.End, 0);
                    decoded = "";
                }
                else
                {
                    var end = scanner.SkipElement(token);
                    element = new(token.Start, end.End - token.Start);
                    content = new(token.End, end.Start - token.End);
                    decoded = Decode(scanner.Text, content);
                }
                if (token.Name == "value")
                {
                    valueElement = element;
                    valueContent = token.SelfClosing ? null : content;
                    value = decoded;
                }
                else
                {
                    commentElement = element;
                    commentContent = token.SelfClosing ? null : content;
                    comment = decoded;
                }
            }
            else if (!token.SelfClosing) scanner.SkipElement(token);
        }
        throw scanner.Error(start.Start, $"<data name=\"{name}\"> is not closed");
    }

    /// <summary>The text an element's content stands for: entities and character references resolved, CDATA kept as is, comments dropped, line breaks as <c>\n</c>.</summary>
    internal static string Decode(string text, TextSpan span)
    {
        var builder = new StringBuilder(span.Length);
        int i = span.Start, end = span.End;
        while (i < end)
        {
            char c = text[i];
            if (c == '<')
            {
                if (string.CompareOrdinal(text, i, "<![CDATA[", 0, 9) == 0)
                {
                    int close = text.IndexOf("]]>", i + 9, end - i - 9, StringComparison.Ordinal);
                    if (close < 0) throw new FormatException("A CDATA section is not closed.");
                    AppendNormalized(builder, text, i + 9, close);
                    i = close + 3;
                    continue;
                }
                if (string.CompareOrdinal(text, i, "<!--", 0, 4) == 0)
                {
                    int close = text.IndexOf("-->", i + 4, end - i - 4, StringComparison.Ordinal);
                    if (close < 0) throw new FormatException("A comment is not closed.");
                    i = close + 3;
                    continue;
                }
                // Markup inside a value is not something a .resx holds; keep it rather than lose it.
                builder.Append(c);
                i++;
                continue;
            }
            if (c == '&')
            {
                int semi = text.IndexOf(';', i, Math.Min(end - i, 12));
                if (semi > i && ResolveEntity(text.AsSpan(i + 1, semi - i - 1)) is { } resolved)
                {
                    builder.Append(resolved);
                    i = semi + 1;
                    continue;
                }
                builder.Append(c);
                i++;
                continue;
            }
            if (c == '\r')
            {
                builder.Append('\n');
                i += i + 1 < end && text[i + 1] == '\n' ? 2 : 1;
                continue;
            }
            builder.Append(c);
            i++;
        }
        return builder.ToString();
    }

    private static void AppendNormalized(StringBuilder builder, string text, int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            if (text[i] == '\r')
            {
                builder.Append('\n');
                if (i + 1 < end && text[i + 1] == '\n') i++;
            }
            else builder.Append(text[i]);
        }
    }

    internal static string? ResolveEntity(ReadOnlySpan<char> entity)
    {
        switch (entity)
        {
            case "lt":
                return "<";
            case "gt":
                return ">";
            case "amp":
                return "&";
            case "quot":
                return "\"";
            case "apos":
                return "'";
        }
        if (entity.Length > 1 && entity[0] == '#')
        {
            bool hex = entity[1] is 'x' or 'X';
            var digits = hex ? entity[2..] : entity[1..];
            if (int.TryParse(digits, hex ? System.Globalization.NumberStyles.AllowHexSpecifier : System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var code)
                && code is >= 0 and <= 0x10FFFF && (code < 0xD800 || code > 0xDFFF))
                return char.ConvertFromUtf32(code);
        }
        return null;
    }

    internal static string DetectNewLine(string text)
    {
        int crlf = 0, lf = 0;
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\n')
            {
                if (i > 0 && text[i - 1] == '\r') crlf++; else lf++;
            }
        return lf > crlf ? "\n" : "\r\n";
    }

    private enum TokenKind { Start, End, Other }

    private sealed class Token
    {
        public TokenKind Kind;
        public string Name = "";
        public int Start, End;
        public bool SelfClosing;
        public List<(string Name, string Value, TextSpan Span)> Attributes = [];
        public string? Attribute(string name) => Attributes.FirstOrDefault(a => a.Name == name) is { Name: not null } found ? found.Value : null;
        public TextSpan? AttributeSpan(string name) => Attributes.FirstOrDefault(a => a.Name == name) is { Name: not null } found ? found.Span : null;
    }

    /// <summary>Just enough of an XML tokenizer for .resx: tags with quoted attributes, comments, CDATA, processing instructions and declarations.</summary>
    private sealed class Scanner(string text)
    {
        private int _position;
        public string Text => text;

        public FormatException Error(int offset, string message)
        {
            int line = 1;
            for (int i = 0; i < offset && i < text.Length; i++) if (text[i] == '\n') line++;
            return new FormatException($"{message} (line {line}).");
        }

        public Token? Next()
        {
            while (_position < text.Length)
            {
                int lt = text.IndexOf('<', _position);
                if (lt < 0)
                {
                    _position = text.Length;
                    return null;
                }
                _position = lt;
                if (Matches("<!--"))
                {
                    Skip("-->", lt);
                    continue;
                }
                if (Matches("<![CDATA["))
                {
                    Skip("]]>", lt);
                    continue;
                }
                if (Matches("<?"))
                {
                    Skip("?>", lt);
                    continue;
                }
                if (Matches("<!"))
                {
                    SkipDeclaration(lt);
                    continue;
                }
                if (Matches("</"))
                {
                    int close = text.IndexOf('>', lt);
                    if (close < 0) throw Error(lt, "An end tag is not closed");
                    _position = close + 1;
                    return new Token { Kind = TokenKind.End, Name = text[(lt + 2)..close].Trim(), Start = lt, End = close + 1 };
                }
                return ReadStartTag(lt);
            }
            return null;
        }

        /// <summary>Moves past the end tag that matches <paramref name="start"/> and returns that end tag.</summary>
        public Token SkipElement(Token start)
        {
            int depth = 1;
            while (Next() is { } token)
            {
                if (token.Kind == TokenKind.Start && !token.SelfClosing) depth++;
                else if (token.Kind == TokenKind.End && --depth == 0)
                {
                    if (token.Name != start.Name) throw Error(token.Start, $"<{start.Name}> is closed by </{token.Name}>");
                    return token;
                }
            }
            throw Error(start.Start, $"<{start.Name}> is not closed");
        }

        private bool Matches(string value) => string.CompareOrdinal(text, _position, value, 0, value.Length) == 0;

        private void Skip(string terminator, int start)
        {
            int end = text.IndexOf(terminator, _position + 2, StringComparison.Ordinal);
            if (end < 0) throw Error(start, "Markup is not closed");
            _position = end + terminator.Length;
        }

        private void SkipDeclaration(int start)
        {
            // A DOCTYPE can hold an internal subset in brackets.
            int depth = 0;
            for (int i = _position + 2; i < text.Length; i++)
            {
                if (text[i] == '[') depth++;
                else if (text[i] == ']') depth--;
                else if (text[i] == '>' && depth <= 0)
                {
                    _position = i + 1;
                    return;
                }
            }
            throw Error(start, "A declaration is not closed");
        }

        private Token ReadStartTag(int lt)
        {
            int i = lt + 1;
            int nameStart = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not '>' and not '/') i++;
            var token = new Token { Kind = TokenKind.Start, Name = text[nameStart..i], Start = lt };
            if (token.Name.Length == 0) throw Error(lt, "A tag has no name");
            while (true)
            {
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                if (i >= text.Length) throw Error(lt, $"<{token.Name}> is not closed");
                if (text[i] == '>')
                {
                    token.End = i + 1;
                    break;
                }
                if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '>')
                {
                    token.End = i + 2;
                    token.SelfClosing = true;
                    break;
                }
                int attributeStart = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not '=' and not '>' and not '/') i++;
                var attribute = text[attributeStart..i];
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                if (attribute.Length == 0 || i >= text.Length || text[i] != '=') throw Error(lt, $"An attribute of <{token.Name}> has no value");
                i++;
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                if (i >= text.Length || text[i] is not ('"' or '\'')) throw Error(lt, $"The attribute {attribute} is not quoted");
                char quote = text[i];
                int valueStart = i + 1;
                int valueEnd = text.IndexOf(quote, valueStart);
                if (valueEnd < 0) throw Error(lt, $"The attribute {attribute} is not closed");
                var span = new TextSpan(valueStart, valueEnd - valueStart);
                token.Attributes.Add((attribute, Decode(text, span), span));
                i = valueEnd + 1;
            }
            _position = token.End;
            return token;
        }
    }
}
