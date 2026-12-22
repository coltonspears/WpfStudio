using System.Text;
using System.Xml;

namespace WpfStudio.Core.Resx;

/// <summary>
/// Edits of a .resx file as splices of its text: each returns the new text, in which only the characters the edit is about
/// changed. Indentation and line breaks of new lines copy the entries around them, so the file looks as if written by hand
/// or by Visual Studio, whichever it was. A name that is not in the file is an <see cref="ArgumentException"/>.
/// </summary>
public static class ResxEdits
{
    /// <summary>Sets an entry's value, adding the entry at the end when the file does not have it.</summary>
    public static string SetValue(ResxFile file, string name, string value, string comment = "")
    {
        if (file.Find(name) is not { } entry) return Add(file, name, value, comment);
        if (!entry.IsString) throw new InvalidOperationException($"{name} is a {entry.TypeName}, which is edited in its own file, not as text.");
        if (entry.IsEmptyElement || entry.ValueElement is null) return Replace(file.Text, entry.Element, Element(file, entry, name, value, entry.Comment));
        var builder = new StringBuilder(file.Text.Length + value.Length);
        var encoded = EncodeText(value, file.NewLine);
        if (entry.ValueContent is { } content) Splice(builder, file.Text, [(content, encoded), .. PreserveSpace(entry, value)]);
        else Splice(builder, file.Text, [(entry.ValueElement.Value, $"<value>{encoded}</value>"), .. PreserveSpace(entry, value)]);
        return builder.ToString();
    }

    /// <summary>Sets an entry's comment; an empty comment removes the <c>&lt;comment&gt;</c> element.</summary>
    public static string SetComment(ResxFile file, string name, string comment)
    {
        var entry = file.Find(name) ?? throw new ArgumentException($"There is no entry named {name}.", nameof(name));
        if (entry.IsEmptyElement) return Replace(file.Text, entry.Element, Element(file, entry, name, entry.Value, comment));
        if (entry.CommentElement is { } element)
        {
            if (comment.Length == 0) return Replace(file.Text, LineOf(file.Text, element), "");
            return entry.CommentContent is { } content
                ? Replace(file.Text, content, EncodeText(comment, file.NewLine))
                : Replace(file.Text, element, $"<comment>{EncodeText(comment, file.NewLine)}</comment>");
        }
        if (comment.Length == 0) return file.Text;
        // The comment goes on its own line after the value, indented like it.
        var after = entry.ValueElement ?? new TextSpan(entry.StartTag.End, 0);
        var indent = entry.ValueElement is { } value ? IndentOf(file.Text, value.Start) : IndentOf(file.Text, entry.Element.Start) + ChildIndentStep(file);
        return Replace(file.Text, new(after.End, 0), file.NewLine + indent + $"<comment>{EncodeText(comment, file.NewLine)}</comment>");
    }

    /// <summary>Adds a string entry after the last one, or as the first when there is none.</summary>
    public static string Add(ResxFile file, string name, string value, string comment = "")
    {
        if (file.Find(name) is not null) throw new ArgumentException($"{name} is already in the file.", nameof(name));
        var element = NewElement(file, name, value, comment);
        return InsertAfterLast(file, element);
    }

    /// <summary>Removes an entry, with its line when it is alone on it.</summary>
    public static string Remove(ResxFile file, string name)
    {
        var entry = file.Find(name) ?? throw new ArgumentException($"There is no entry named {name}.", nameof(name));
        return Replace(file.Text, LineOf(file.Text, entry.Element), "");
    }

    /// <summary>Renames an entry; its value, comment and place stay.</summary>
    public static string Rename(ResxFile file, string name, string newName)
    {
        var entry = file.Find(name) ?? throw new ArgumentException($"There is no entry named {name}.", nameof(name));
        if (name == newName) return file.Text;
        if (file.Find(newName) is not null) throw new ArgumentException($"{newName} is already in the file.", nameof(newName));
        return Replace(file.Text, entry.NameValue, EncodeAttribute(newName, file.Text[entry.NameValue.Start - 1]));
    }

    /// <summary>Copies an entry, with any type, under a new name, directly after it.</summary>
    public static string Duplicate(ResxFile file, string name, string newName)
    {
        var entry = file.Find(name) ?? throw new ArgumentException($"There is no entry named {name}.", nameof(name));
        if (file.Find(newName) is not null) throw new ArgumentException($"{newName} is already in the file.", nameof(newName));
        var line = LineOf(file.Text, entry.Element);
        string copy = file.Text.Substring(line.Start, line.Length);
        int nameAt = entry.NameValue.Start - line.Start;
        copy = copy[..nameAt] + EncodeAttribute(newName, file.Text[entry.NameValue.Start - 1]) + copy[(nameAt + entry.NameValue.Length)..];
        // A copy of an element that shares its line with other markup gets a line of its own.
        if (line.Length == entry.Element.Length) copy = file.NewLine + IndentOf(file.Text, entry.Element.Start) + copy;
        return Replace(file.Text, new(line.End, 0), copy);
    }

    /// <summary>
    /// The text of a new culture file: the neutral file with its entries removed, so it keeps the header, schema and the
    /// comments that explain the format, as Visual Studio's own new files do.
    /// </summary>
    public static string EmptyCopy(ResxFile neutral)
    {
        var text = neutral.Text;
        foreach (var entry in neutral.Entries.Reverse())
            text = Replace(text, LineOf(text, entry.Element), "");
        return text;
    }

    /// <summary>
    /// Escapes element text: <c>&amp;</c>, <c>&lt;</c>, <c>&gt;</c>. A <c>\n</c> becomes the file's own line break; a carriage
    /// return becomes <c>&amp;#xD;</c>, because a parser reads a written one, or a written CRLF, as <c>\n</c>, and the value
    /// would no longer be the same string. Callers that take typed text pass it through <see cref="NormalizeNewLines"/> first.
    /// </summary>
    public static string EncodeText(string value, string newLine)
    {
        EnsureWritable(value, nameof(value));
        var builder = new StringBuilder(value.Length + 8);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            switch (c)
            {
                case '&':
                    builder.Append("&amp;");
                    break;
                case '<':
                    builder.Append("&lt;");
                    break;
                case '>':
                    builder.Append("&gt;");
                    break;
                case '\r':
                    builder.Append("&#xD;");
                    break;
                case '\n':
                    builder.Append(newLine);
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }
        return builder.ToString();
    }

    /// <summary>
    /// Why <paramref name="value"/> cannot be written to a .resx, or null when it can: XML has no form, not even a character
    /// reference, for control characters other than tab and line breaks, for U+FFFE and U+FFFF, or for half a surrogate pair.
    /// </summary>
    public static string? InvalidCharacter(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                i++;
                continue;
            }
            if (!XmlConvert.IsXmlChar(c))
                return $"The text holds U+{(int)c:X4}, which a .resx cannot store: XML has no way to write it.";
        }
        return null;
    }

    private static void EnsureWritable(string value, string what)
    {
        if (InvalidCharacter(value) is { } reason) throw new ArgumentException(reason, what);
    }

    /// <summary>Line breaks as <c>\n</c>, as reading the file gives them, so a typed value compares equal to a read one.</summary>
    public static string NormalizeNewLines(string value) => value.Replace("\r\n", "\n").Replace('\r', '\n');

    private static string EncodeAttribute(string value, char quote)
    {
        EnsureWritable(value, nameof(value));
        var builder = new StringBuilder(value.Length);
        foreach (char c in value)
            builder.Append(c switch
            {
                '&' => "&amp;", '<' => "&lt;", '"' when quote == '"' => "&quot;", '\'' when quote == '\'' => "&apos;",
                '\n' => "&#xA;", '\r' => "&#xD;", '\t' => "&#x9;", _ => c.ToString()
            });
        return builder.ToString();
    }

    // A value whose leading or trailing white space or line breaks matter needs xml:space="preserve", which Visual Studio always writes.
    private static IEnumerable<(TextSpan, string)> PreserveSpace(ResxEntry entry, string value)
    {
        if (entry.PreservesSpace || value.Length == 0 || (!char.IsWhiteSpace(value[0]) && !char.IsWhiteSpace(value[^1]) && !value.Contains('\n') && !value.Contains('\r'))) yield break;
        int at = entry.StartTag.End - 1;
        yield return (new TextSpan(at, 0), " xml:space=\"preserve\"");
    }

    private static string NewElement(ResxFile file, string name, string value, string comment, string? indent = null)
    {
        var (entryIndent, child) = Indents(file);
        indent ??= entryIndent;
        var nl = file.NewLine;
        var builder = new StringBuilder();
        builder.Append(indent).Append("<data name=\"").Append(EncodeAttribute(name, '"')).Append("\" xml:space=\"preserve\">").Append(nl);
        builder.Append(indent).Append(child).Append("<value>").Append(EncodeText(value, nl)).Append("</value>").Append(nl);
        if (comment.Length != 0) builder.Append(indent).Append(child).Append("<comment>").Append(EncodeText(comment, nl)).Append("</comment>").Append(nl);
        builder.Append(indent).Append("</data>");
        return builder.ToString();
    }

    // A replacement for an element that stands where it is: its first line is not indented again.
    private static string Element(ResxFile file, ResxEntry entry, string name, string value, string comment)
    {
        var indent = IndentOf(file.Text, entry.Element.Start);
        return NewElement(file, name, value, comment, indent)[indent.Length..];
    }

    private static string InsertAfterLast(ResxFile file, string element)
    {
        var text = file.Text;
        var nl = file.NewLine;
        if (file.Entries.Count > 0)
        {
            var last = file.Entries[^1].Element;
            int end = last.End;
            int lineEnd = end;
            while (lineEnd < text.Length && text[lineEnd] is ' ' or '\t') lineEnd++;
            if (lineEnd < text.Length && text[lineEnd] is '\r' or '\n')
            {
                lineEnd += text[lineEnd] == '\r' && lineEnd + 1 < text.Length && text[lineEnd + 1] == '\n' ? 2 : 1;
                return Replace(text, new(lineEnd, 0), element + nl);
            }
            return Replace(text, new(end, 0), nl + element);
        }
        // No entries: before </root>, on a line of its own.
        int rootEnd = file.RootContentEnd;
        // <root /> has no inside to put the entry in: it becomes <root> and </root> around it.
        if (file.RootContentStart == rootEnd && rootEnd >= 2 && text[rootEnd - 1] == '>' && text[rootEnd - 2] == '/')
        {
            int slash = rootEnd - 2;
            while (slash > 0 && text[slash - 1] is ' ' or '\t' or '\r' or '\n') slash--;
            var rootIndent = IndentOf(text, text.LastIndexOf("<root", slash, StringComparison.Ordinal));
            return Replace(text, new(slash, rootEnd - slash), ">" + nl + element + nl + rootIndent + "</root>");
        }
        int lineStart = rootEnd;
        while (lineStart > 0 && text[lineStart - 1] is ' ' or '\t') lineStart--;
        if (lineStart > 0 && text[lineStart - 1] == '\n') return Replace(text, new(lineStart, 0), element + nl);
        return Replace(text, new(rootEnd, 0), nl + element + nl);
    }

    /// <summary>The indentation of entries and of their children, copied from the file or two spaces each.</summary>
    private static (string Entry, string ChildStep) Indents(ResxFile file)
    {
        foreach (var entry in file.Entries.Reverse())
        {
            var indent = IndentOf(file.Text, entry.Element.Start);
            if (!IsLineStart(file.Text, entry.Element.Start)) continue;
            if (entry.ValueElement is { } value && IsLineStart(file.Text, value.Start))
            {
                var child = IndentOf(file.Text, value.Start);
                if (child.StartsWith(indent, StringComparison.Ordinal) && child.Length > indent.Length) return (indent, child[indent.Length..]);
            }
            return (indent, indent.Length > 0 ? indent : "  ");
        }
        // The first entry is indented like the other children of <root>, such as the resheaders.
        int i = file.RootContentStart;
        var text = file.Text;
        while (i < file.RootContentEnd)
        {
            int lt = text.IndexOf('<', i, file.RootContentEnd - i);
            if (lt < 0) break;
            if (IsLineStart(text, lt) && string.CompareOrdinal(text, lt, "<!--", 0, 4) != 0)
            {
                var indent = IndentOf(text, lt);
                return (indent, indent.Length > 0 ? indent : "  ");
            }
            i = lt + 1;
        }
        return ("  ", "  ");
    }

    private static string ChildIndentStep(ResxFile file) => Indents(file).ChildStep;

    private static bool IsLineStart(string text, int offset)
    {
        int i = offset;
        while (i > 0 && text[i - 1] is ' ' or '\t') i--;
        return i == 0 || text[i - 1] == '\n';
    }

    private static string IndentOf(string text, int offset)
    {
        int i = offset;
        while (i > 0 && text[i - 1] is ' ' or '\t') i--;
        return text[i..offset];
    }

    /// <summary>The span widened to whole lines when nothing else is on them, so removing it leaves no blank line.</summary>
    private static TextSpan LineOf(string text, TextSpan span)
    {
        int start = span.Start;
        while (start > 0 && text[start - 1] is ' ' or '\t') start--;
        bool startsLine = start == 0 || text[start - 1] == '\n';
        int end = span.End;
        while (end < text.Length && text[end] is ' ' or '\t') end++;
        bool endsLine = end == text.Length || text[end] is '\r' or '\n';
        if (!startsLine || !endsLine) return span;
        if (end < text.Length) end += text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1;
        return new(start, end - start);
    }

    private static string Replace(string text, TextSpan span, string replacement) =>
        string.Concat(text.AsSpan(0, span.Start), replacement, text.AsSpan(span.End));

    private static void Splice(StringBuilder builder, string text, IEnumerable<(TextSpan Span, string Text)> edits)
    {
        int cursor = 0;
        foreach (var (span, replacement) in edits.OrderBy(edit => edit.Span.Start))
        {
            builder.Append(text, cursor, span.Start - cursor).Append(replacement);
            cursor = span.End;
        }
        builder.Append(text, cursor, text.Length - cursor);
    }
}
