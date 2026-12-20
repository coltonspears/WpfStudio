using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Wpf.XamlAbbreviation;

/// <summary>A piece of an expanded line: text, or an empty value to fill in (a tab stop).</summary>
public readonly record struct XamlAbbreviationSegment(string Text, bool IsField);

/// <summary>One line of an expansion, <see cref="Depth"/> levels deeper than the line the expansion starts on.</summary>
public sealed record XamlAbbreviationLine(int Depth, IReadOnlyList<XamlAbbreviationSegment> Segments)
{
    public bool IsBlank => Segments.All(segment => !segment.IsField && string.IsNullOrWhiteSpace(segment.Text));
}

/// <summary>How expanded markup is laid out: one level of indentation, the line break, and the indentation of the line it goes on.</summary>
public sealed record XamlAbbreviationFormat(string IndentUnit, string NewLine, string BaseIndentation)
{
    /// <summary>Four spaces a level and '\n', the form snippet bodies are written in.</summary>
    public static XamlAbbreviationFormat Default { get; } = new("    ", "\n", "");
}

/// <summary>Expanded markup and where its empty values are, as offsets into <see cref="Text"/>.</summary>
public sealed record XamlAbbreviationText(string Text, IReadOnlyList<int> Fields);

/// <summary>The markup an abbreviation writes, as lines that can be laid out for any indentation.</summary>
public sealed class XamlAbbreviationExpansion(IReadOnlyList<XamlAbbreviationLine> lines)
{
    public IReadOnlyList<XamlAbbreviationLine> Lines { get; } = lines;

    /// <summary>The markup as text. The first line is not indented, since it goes where the abbreviation was.</summary>
    public XamlAbbreviationText Render(XamlAbbreviationFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        var text = new StringBuilder();
        var fields = new List<int>();
        for (int i = 0; i < Lines.Count; i++)
        {
            var line = Lines[i];
            if (i > 0) text.Append(format.NewLine);
            if (line.IsBlank) continue;
            if (i > 0)
            {
                text.Append(format.BaseIndentation);
                for (int level = 0; level < line.Depth; level++) text.Append(format.IndentUnit);
            }
            foreach (var segment in line.Segments)
                if (segment.IsField) fields.Add(text.Length); else text.Append(segment.Text);
        }
        return new(text.ToString(), fields);
    }

    /// <summary>
    /// The markup as a snippet body: '\n' and four spaces a level, which the editor turns into its own line breaks and
    /// indentation; each empty value a field to Tab to, and the caret at the end when they are done.
    /// </summary>
    public string SnippetBody()
    {
        var body = new StringBuilder();
        int field = 0;
        for (int i = 0; i < Lines.Count; i++)
        {
            var line = Lines[i];
            if (i > 0) body.Append('\n');
            if (line.IsBlank) continue;
            if (i > 0) body.Append(' ', 4 * line.Depth);
            foreach (var segment in line.Segments)
                if (segment.IsField) body.Append("$field").Append((++field).ToString(CultureInfo.InvariantCulture)).Append("=$");
                else body.Append(segment.Text.Replace("$", "$$", StringComparison.Ordinal));
        }
        return body.Append("$end$").ToString();
    }
}

/// <summary>
/// Writes the markup of an abbreviation: elements self-closed when empty and their children on lines of their own,
/// <c>$</c> numbering under <c>*n</c>, text in the element's content property, rows and columns of a grid, and attached
/// properties of the parent panel. It writes what it is told: whether the types and properties exist is for the XAML checks.
/// </summary>
public static partial class XamlAbbreviationExpander
{
    /// <summary>An expansion writes at most this many elements, so that <c>g*100&gt;btn*100</c> asks again rather than stalling the editor.</summary>
    public const int MaximumElements = 10000;

    /// <summary>The markup <paramref name="abbreviation"/> writes, or why it cannot.</summary>
    public static (XamlAbbreviationExpansion? Expansion, XamlAbbreviationError? Error) Expand(string abbreviation) => Build(abbreviation, null);

    /// <summary>
    /// The markup <paramref name="abbreviation"/> writes with <paramref name="content"/> inside its innermost element (the
    /// last element, then its last child, and so on), after that element's own children. When the innermost element is
    /// repeated, each copy gets the content. Content lines are kept as they are, indented one level deeper than the element.
    /// </summary>
    public static (XamlAbbreviationExpansion? Expansion, XamlAbbreviationError? Error) Wrap(string abbreviation, IReadOnlyList<string> content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Build(abbreviation, content);
    }

    private static (XamlAbbreviationExpansion?, XamlAbbreviationError?) Build(string abbreviation, IReadOnlyList<string>? content)
    {
        var (nodes, error) = XamlAbbreviationParser.Parse(abbreviation);
        if (nodes is null) return (null, error);
        if (Count(nodes) > MaximumElements)
            return (null, new($"It would write more than {MaximumElements} elements; repeat less", 1));
        var writer = new Writer(content is null ? null : Innermost(nodes), content);
        writer.Write(nodes, 0, (0, 1));
        return (new XamlAbbreviationExpansion(writer.Lines), null);
    }

    private static long Count(IReadOnlyList<XamlAbbreviationNode> nodes)
    {
        long total = 0;
        foreach (var node in nodes)
        {
            total += node.Repeat * (Written(node) + Count(node.Children));
            if (total > MaximumElements) return total;
        }
        return total;
    }

    /// <summary>The elements a node writes by itself: the element, and a grid's definitions with the property element around each list.</summary>
    private static long Written(XamlAbbreviationNode node) => node is XamlAbbreviationElementNode element
        ? 1 + (element.Rows is { } rows ? rows.Count + 1 : 0) + (element.Columns is { } columns ? columns.Count + 1 : 0)
        : 0;

    private static XamlAbbreviationElementNode Innermost(IReadOnlyList<XamlAbbreviationNode> nodes)
    {
        var last = nodes[^1];
        return last is XamlAbbreviationElementNode { Children.Count: 0 } element ? element : Innermost(last.Children);
    }

    /// <summary>
    /// Replaces <c>$</c> numbering: <c>$</c> is the copy's number from 1, <c>$$</c> pads it to two digits, <c>$@3</c> counts
    /// from 3, <c>$@-</c> counts down to 1 and <c>$@-3</c> down to 3. <c>\$</c> writes a dollar sign. Outside a repeat, the number is 1.
    /// </summary>
    public static string Number(string value, int index, int count)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!value.Contains('$', StringComparison.Ordinal)) return value;
        var result = new StringBuilder(value.Length + 4);
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length && value[i + 1] == '$')
            {
                result.Append('$');
                i++;
                continue;
            }
            if (value[i] != '$')
            {
                result.Append(value[i]);
                continue;
            }
            int width = 0;
            while (i < value.Length && value[i] == '$')
            {
                width++;
                i++;
            }
            bool down = false;
            int start = 1;
            if (i + 1 < value.Length && value[i] == '@' && (value[i + 1] == '-' || char.IsAsciiDigit(value[i + 1])))
            {
                i++;
                if (value[i] == '-')
                {
                    down = true;
                    i++;
                }
                int digits = i;
                while (i < value.Length && char.IsAsciiDigit(value[i])) i++;
                if (i > digits) start = int.Parse(value.AsSpan(digits, Math.Min(i - digits, 9)), NumberStyles.None, CultureInfo.InvariantCulture);
            }
            i--;
            int number = down ? start + (count - 1 - index) : start + index;
            result.Append(number.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0'));
        }
        return result.ToString();
    }

    /// <summary>Escapes what an attribute value cannot hold. An entity already written, such as <c>&amp;amp;</c>, is kept.</summary>
    public static string EscapeAttribute(string value) => Escape(value, attribute: true);

    /// <summary>Escapes what text between tags cannot hold.</summary>
    public static string EscapeText(string value) => Escape(value, attribute: false);

    private static string Escape(string value, bool attribute)
    {
        var result = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            switch (value[i])
            {
                case '&' when !Entity().IsMatch(value.AsSpan(i)):
                    result.Append("&amp;");
                    break;
                case '<':
                    result.Append("&lt;");
                    break;
                case '>' when !attribute:
                    result.Append("&gt;");
                    break;
                case '"' when attribute:
                    result.Append("&quot;");
                    break;
                default:
                    result.Append(value[i]);
                    break;
            }
        }
        return result.ToString();
    }

    [GeneratedRegex(@"^&(?:#[0-9]+|#x[0-9A-Fa-f]+|[A-Za-z][A-Za-z0-9]*);")]
    private static partial Regex Entity();

    private sealed class Writer(XamlAbbreviationElementNode? innermost, IReadOnlyList<string>? content)
    {
        public List<XamlAbbreviationLine> Lines { get; } = [];

        public void Write(IReadOnlyList<XamlAbbreviationNode> nodes, int depth, (int Index, int Count) number)
        {
            foreach (var node in nodes)
                for (int copy = 0; copy < node.Repeat; copy++)
                {
                    var current = node.Repeat > 1 ? (copy, node.Repeat) : number;
                    if (node is XamlAbbreviationElementNode element) WriteElement(element, depth, current);
                    else Write(node.Children, depth, current);
                }
        }

        private void Line(int depth, List<XamlAbbreviationSegment> segments) => Lines.Add(new(depth, segments));
        private void Line(int depth, string text) => Lines.Add(new(depth, [new(text, false)]));

        private void WriteElement(XamlAbbreviationElementNode element, int depth, (int Index, int Count) number)
        {
            string Numbered(string value) => Number(value, number.Index, number.Count);
            var tag = new List<XamlAbbreviationSegment>();
            var start = new StringBuilder("<").Append(element.TypeName);
            void Attribute(string name, string value) => start.Append(' ').Append(name).Append("=\"").Append(EscapeAttribute(value)).Append('"');

            foreach (var part in element.Parts.Where(part => part.Kind == XamlAbbreviationPartKind.Name)) Attribute("x:Name", Numbered(part.Value));
            foreach (var (name, value) in XamlAbbreviationNames.ImpliedAttributes(element.WrittenName))
                if (!element.Parts.Any(part => part.Name == name)) Attribute(name, value);
            foreach (var part in element.Parts)
            {
                switch (part.Kind)
                {
                    case XamlAbbreviationPartKind.Name:
                        break;
                    case XamlAbbreviationPartKind.Style:
                        Attribute("Style", "{StaticResource " + Numbered(part.Value) + "}");
                        break;
                    case XamlAbbreviationPartKind.Binding:
                        Attribute(part.Name, "{Binding " + Numbered(part.Value) + "}");
                        break;
                    case XamlAbbreviationPartKind.EmptyAttribute:
                        start.Append(' ').Append(part.Name).Append("=\"");
                        tag.Add(new(start.ToString(), false));
                        tag.Add(new("", true));
                        start.Clear().Append('"');
                        break;
                    default:
                        Attribute(part.Name, Numbered(part.Value));
                        break;
                }
            }
            string? text = null;
            if (element.Text is { } written)
            {
                var value = Numbered(written);
                if (XamlAbbreviationNames.ContentProperty(element.TypeName) is { } property)
                    Attribute(property, value.StartsWith('{') ? "{}" + value : value); // {} keeps text that starts with a brace from being read as a markup extension.
                else text = EscapeText(value);
            }

            bool wraps = content is not null && ReferenceEquals(element, innermost);
            bool body = element.Children.Count > 0 || element.Rows is not null || element.Columns is not null || wraps;
            if (!body)
            {
                start.Append(text is null ? " />" : ">" + text + "</" + element.TypeName + ">");
                tag.Add(new(start.ToString(), false));
                Line(depth, tag);
                return;
            }
            tag.Add(new(start.Append('>').ToString(), false));
            Line(depth, tag);
            if (text is not null) Line(depth + 1, text);
            Definitions(element.TypeName, "Row", "Height", element.Rows, depth + 1, Numbered);
            Definitions(element.TypeName, "Column", "Width", element.Columns, depth + 1, Numbered);
            Write(element.Children, depth + 1, number);
            if (wraps)
                foreach (var line in content!) Lines.Add(new(depth + 1, [new(line, false)]));
            Line(depth, "</" + element.TypeName + ">");
        }

        private void Definitions(string owner, string kind, string size, IReadOnlyList<string>? sizes, int depth, Func<string, string> numbered)
        {
            if (sizes is null) return;
            Line(depth, $"<{owner}.{kind}Definitions>");
            foreach (var value in sizes) Line(depth + 1, $"<{kind}Definition {size}=\"{EscapeAttribute(numbered(value))}\" />");
            Line(depth, $"</{owner}.{kind}Definitions>");
        }
    }
}
