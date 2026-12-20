using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.Core.Resx;
using Element = WpfStudio.Core.Wpf.XamlPropertySourceDocument.Element;
using PartKind = WpfStudio.Core.Wpf.XamlPropertySourceDocument.PartKind;

namespace WpfStudio.Core.Wpf.XamlLocalise;

/// <summary>
/// Finds the text in a XAML file that a person will read and that could move to a .resx: attribute values of display
/// properties, setter values, element text and property-element text. It reads the file with the same strict, position-keeping
/// parser the property editor uses, so every finding knows the exact characters to replace and nothing else in the file moves.
/// </summary>
public static class XamlLocaliseScanner
{
    private const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private const string XamlLanguage = "http://schemas.microsoft.com/winfx/2006/xaml";
    private const string Design = "http://schemas.microsoft.com/expression/blend/2008";

    /// <summary>Properties whose value is text a person reads, by name alone.</summary>
    private static readonly HashSet<string> TextProperties = new(StringComparer.Ordinal)
    {
        "Text", "Content", "Header", "Title", "ToolTip", "Watermark", "Placeholder", "Label", "Description", "Caption", "Subtitle", "Message",
        "InputGestureText",
    };

    /// <summary>Attached properties that are text a person (or a screen reader) reads.</summary>
    private static readonly HashSet<string> TextAttachedProperties = new(StringComparer.Ordinal)
    {
        "AutomationProperties.Name", "AutomationProperties.HelpText", "ToolTipService.ToolTip",
    };

    /// <summary>Any attached property of an owner named like this is taken as text (a <c>local:SearchPlaceholder.Value</c>).</summary>
    private static readonly string[] TextOwnerSuffixes = ["Placeholder", "Watermark", "ToolTip", "Header", "Title"];

    /// <summary>WPF elements whose text content goes to a known property, which the text becomes an attribute of.</summary>
    private static readonly Dictionary<string, string> ContentProperties = new(StringComparer.Ordinal)
    {
        ["TextBlock"] = "Text", ["Run"] = "Text", ["AccessText"] = "Text", ["Label"] = "Content",
        ["Button"] = "Content", ["CheckBox"] = "Content", ["RadioButton"] = "Content", ["ToggleButton"] = "Content", ["RepeatButton"] = "Content",
        ["MenuItem"] = "Header", ["ToolTip"] = "Content",
    };

    /// <summary>WPF elements whose content is usually more than a caption: only text in their <c>.Header</c> property element is moved.</summary>
    private static readonly HashSet<string> HeaderOnly = new(StringComparer.Ordinal) { "GroupBox", "Expander", "TabItem" };

    /// <summary>True for a file under the project's <c>bin</c> or <c>obj</c> folder, which is build output and never scanned.</summary>
    public static bool IsBuildOutput(string projectDirectory, string path)
    {
        var relative = System.IO.Path.GetRelativePath(projectDirectory, path);
        foreach (var part in relative.Split(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar))
            if (part.Equals("bin", StringComparison.OrdinalIgnoreCase) || part.Equals("obj", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>The texts of one file, or why it was skipped (the parser's message for XAML that does not parse).</summary>
    public static XamlLocaliseFileScan Scan(string path, string text)
    {
        XamlPropertySourceDocument document;
        try
        {
            document = XamlPropertySourceDocument.Parse(text);
        }
        catch (XmlException exception)
        {
            return new(path, text, [], exception.Message);
        }
        var scanner = new FileScanner(path, text);
        if (document.Elements.Count > 0) scanner.Visit(document.Elements[0]);
        // In reading order: an element's own text is visited before its children's.
        return new(path, text, scanner.Findings.OrderBy(finding => finding.Offset).ToArray());
    }

    /// <summary>
    /// True when <paramref name="name"/> is a property whose value is text a person reads. <paramref name="typeQualified"/> allows
    /// <c>Button.Content</c>, as a setter's property or a property element names it; an attribute with a dot is attached.
    /// </summary>
    public static bool IsTextProperty(string name, bool typeQualified)
    {
        name = name.Trim().TrimStart('(').TrimEnd(')');
        int colon = name.IndexOf(':');
        if (colon >= 0) name = name[(colon + 1)..];
        int dot = name.LastIndexOf('.');
        if (dot < 0) return TextProperties.Contains(name);
        var owner = name[..dot];
        var member = name[(dot + 1)..];
        if (TextAttachedProperties.Contains(owner + "." + member)) return true;
        if (TextOwnerSuffixes.Any(suffix => owner.EndsWith(suffix, StringComparison.Ordinal))) return true;
        return typeQualified && TextProperties.Contains(member);
    }

    /// <summary>
    /// Why a text is listed without being ticked: shortcut text, a single character, or a value without spaces that holds a dot,
    /// slash, underscore, # or a digit (a name, path, address, format or number with a unit). Null when it reads like a sentence.
    /// </summary>
    public static string? NoteFor(string property, string text)
    {
        if (property.EndsWith("InputGestureText", StringComparison.Ordinal)) return "Shortcut text such as Ctrl+S is usually the same in every language.";
        var trimmed = text.Trim();
        if (new StringInfo(trimmed).LengthInTextElements == 1) return "A single character.";
        if (!trimmed.Any(char.IsWhiteSpace) && trimmed.Any(c => c is '.' or '/' or '\\' or '_' or '#' || char.IsDigit(c)))
            return "Looks like a name, path, address, format or number rather than words.";
        return null;
    }

    /// <summary>False for text nobody reads as words: empty, white space only, or without a single letter.</summary>
    public static bool IsReadable(string text) => !string.IsNullOrWhiteSpace(text) && text.Any(char.IsLetter);

    /// <summary>Element content as XAML shows it: runs of spaces, tabs and line breaks become one space and the ends are trimmed.</summary>
    public static string CollapseWhiteSpace(string text)
    {
        var builder = new StringBuilder(text.Length);
        bool space = false;
        foreach (var c in text)
        {
            if (c is ' ' or '\t' or '\r' or '\n')
            {
                space = true;
                continue;
            }
            if (space && builder.Length > 0) builder.Append(' ');
            space = false;
            builder.Append(c);
        }
        return builder.ToString();
    }

    private sealed class FileScanner(string path, string text)
    {
        private readonly List<int> _lineStarts = LineStarts(text);
        private readonly string _newLine = ResxFile.DetectNewLine(text);
        public List<XamlLocaliseFinding> Findings { get; } = [];

        public void Visit(Element element)
        {
            var ns = element.Xml.Name.NamespaceName;
            // Design-time data and x: content (x:Code, x:XData) are never shown to a user.
            if (ns is XamlLanguage or Design) return;
            bool propertyElement = element.Xml.Name.LocalName.Contains('.', StringComparison.Ordinal);
            if (propertyElement) VisitPropertyElement(element);
            else
            {
                VisitAttributes(element);
                VisitContent(element);
            }
            foreach (var child in element.Children) Visit(child);
        }

        private void VisitAttributes(Element element)
        {
            bool setter = IsSetter(element);
            foreach (var attribute in element.Attributes)
            {
                var xml = attribute.Xml;
                if (xml.IsNamespaceDeclaration || xml.Name.NamespaceName is XamlLanguage or Design || xml.Name.Namespace == XNamespace.Xml) continue;
                string property;
                XamlLocaliseShape shape;
                if (setter)
                {
                    if (xml.Name.LocalName != "Value" || SetterProperty(element) is not { } setterProperty) continue;
                    property = setterProperty;
                    shape = XamlLocaliseShape.SetterValue;
                }
                else
                {
                    if (!IsTextProperty(xml.Name.LocalName, typeQualified: false)) continue;
                    property = xml.Name.LocalName;
                    shape = XamlLocaliseShape.Attribute;
                }
                var value = xml.Value;
                if (value.StartsWith("{}", StringComparison.Ordinal)) value = value[2..];
                else if (value.StartsWith('{')) continue;
                if (!IsReadable(value)) continue;
                Add(element, attribute.ValueStart, property, value, shape, NoteFor(property, value), null,
                    new TextSpan(attribute.ValueStart, attribute.ValueEnd - attribute.ValueStart));
            }
        }

        private void VisitContent(Element element)
        {
            if (element.Parts.Count == 0) return;
            bool hasChildren = element.Parts.Any(part => part.Kind == PartKind.Element);
            if (hasChildren)
            {
                // Each run of words next to child elements is listed, so it is not forgotten, but moved by hand.
                var childName = element.Children.First().Name;
                foreach (var part in element.Parts.Where(part => part.Kind is PartKind.Text or PartKind.CData))
                {
                    var run = CollapseWhiteSpace(DecodeText(part.Start, part.End, part.Kind == PartKind.CData));
                    if (!IsReadable(run)) continue;
                    Add(element, FirstNonWhiteSpace(part.Start, part.End), "text", run, XamlLocaliseShape.MixedText, null,
                        $"The text sits next to child elements (such as {childName}), so it is moved by hand: put it in a Run, or split the element.", default);
                }
                return;
            }
            var content = element.Xml.Value;
            var shown = PreservesSpace(element.Xml) ? content : CollapseWhiteSpace(content);
            if (!IsReadable(shown)) return;
            int at = FirstNonWhiteSpace(element.StartTagEnd, element.CloseTagStart);
            var local = element.Xml.Name.LocalName;
            bool wpf = element.Xml.Name.NamespaceName == Presentation;
            string? blocked = null;
            string property = "text";
            if (element.Parts.Any(part => part.Kind is PartKind.Comment or PartKind.Instruction))
                blocked = "A comment sits inside the text, so it is moved by hand.";
            else if (wpf && HeaderOnly.Contains(local))
                blocked = $"This is the content of the {local}, which is left alone: only text in {local}.Header is moved.";
            else if (!wpf || !ContentProperties.TryGetValue(local, out var known))
                blocked = $"WpfStudio does not know which property {element.Name} puts its text in, so it is moved by hand.";
            else
            {
                property = known;
                if (element.Xml.Attribute(known) is not null) blocked = $"The element also sets {known}, which XAML does not allow.";
            }
            if (blocked is not null)
            {
                Add(element, at, property, shown, XamlLocaliseShape.ElementText, null, blocked, default);
                return;
            }
            // <TextBlock Margin="2">Save</TextBlock> becomes <TextBlock Margin="2" Text="…" />: the attribute goes after the
            // others and everything from ">" to the end tag becomes "/>".
            var (insertAt, separator) = AttributeInsertion(element);
            bool spaceBefore = element.CloseMarkerStart > 0 && char.IsWhiteSpace(text[element.CloseMarkerStart - 1]);
            Add(element, at, property, shown, XamlLocaliseShape.ElementText, NoteFor(property, shown), null,
                new TextSpan(element.CloseMarkerStart, element.End - element.CloseMarkerStart), spaceBefore ? "/>" : " />", insertAt, property, separator);
        }

        private void VisitPropertyElement(Element element)
        {
            var parent = element.Parent;
            if (parent is null || element.Parts.Count == 0) return;
            var local = element.Xml.Name.LocalName;
            int dot = local.LastIndexOf('.');
            var owner = local[..dot];
            var member = local[(dot + 1)..];
            // A property of the element's own type becomes a plain attribute (Content); an attached one keeps its owner as written.
            bool ownType = owner == parent.Xml.Name.LocalName && element.Xml.Name.Namespace == parent.Xml.Name.Namespace;
            var attributeName = ownType ? member : element.Name;
            string property;
            if (IsSetter(parent) && ownType && member == "Value")
            {
                if (SetterProperty(parent) is not { } setterProperty) return;
                property = setterProperty;
            }
            else if (IsTextProperty(local, typeQualified: true)) property = ownType ? member : local;
            else return;
            // Text next to child elements of a property element is mixed content, which a person sorts out; it is rare enough
            // in property elements that it is not listed.
            if (element.Parts.Any(part => part.Kind == PartKind.Element)) return;
            var content = element.Xml.Value;
            var shown = PreservesSpace(element.Xml) ? content : CollapseWhiteSpace(content);
            if (!IsReadable(shown)) return;
            int at = FirstNonWhiteSpace(element.StartTagEnd, element.CloseTagStart);
            if (element.Parts.Any(part => part.Kind is PartKind.Comment or PartKind.Instruction))
            {
                Add(parent, at, property, shown, XamlLocaliseShape.PropertyElement, null, "A comment sits inside the text, so it is moved by hand.", default);
                return;
            }
            // A prefix declared on the property element itself means nothing on the parent, so the attribute it would become
            // could name another property or none: such text is moved by hand rather than written as XAML that may not load.
            if (element.Xml.Attributes().Any(attribute => attribute.IsNamespaceDeclaration))
            {
                Add(parent, at, property, shown, XamlLocaliseShape.PropertyElement, null,
                    $"{element.Name} declares a namespace of its own, which its parent does not have, so it is moved by hand.", default);
                return;
            }
            if (parent.Attributes.Any(attribute => attribute.Name == attributeName))
            {
                Add(parent, at, property, shown, XamlLocaliseShape.PropertyElement, null, $"The element also sets {attributeName}, which XAML does not allow.", default);
                return;
            }
            var (insertAt, separator) = AttributeInsertion(parent);
            Add(parent, at, property, shown, XamlLocaliseShape.PropertyElement, NoteFor(property, shown), null, RemovalSpan(element.Start, element.End), "",
                insertAt, attributeName, separator);
        }

        private void Add(Element element, int offset, string property, string shown, XamlLocaliseShape shape, string? note, string? blocked, TextSpan replace,
            string replaceWith = "", int insertAt = -1, string attributeName = "", string separator = " ")
        {
            var (line, column) = Position(offset);
            Findings.Add(new XamlLocaliseFinding
            {
                Path = path, Offset = offset, Line = line, Column = column, Element = element.Name, ElementName = NameOf(element.Xml),
                Property = property, Text = shown, Shape = shape, Note = blocked is null ? note : null, Blocked = blocked,
                Replace = replace, ReplaceWith = replaceWith, InsertAt = insertAt, AttributeName = attributeName, Separator = separator,
            });
        }

        private static bool IsSetter(Element element) => element.Xml.Name.LocalName == "Setter" && element.Xml.Name.NamespaceName == Presentation;

        /// <summary>The setter's property when it is text a person reads: <c>Content</c>, <c>Button.Content</c>, <c>(AutomationProperties.Name)</c>.</summary>
        private static string? SetterProperty(Element setter)
        {
            var property = setter.Xml.Attribute("Property")?.Value.Trim();
            if (property is null || property.StartsWith('{') || !IsTextProperty(property, typeQualified: true)) return null;
            return property.TrimStart('(').TrimEnd(')');
        }

        private static string NameOf(XElement element) =>
            element.Attribute(XName.Get("Name", XamlLanguage))?.Value ?? element.Attribute("Name")?.Value ?? "";

        private static bool PreservesSpace(XElement element)
        {
            foreach (var ancestor in element.AncestorsAndSelf())
                if (ancestor.Attribute(XNamespace.Xml + "space") is { } space) return space.Value == "preserve";
            return false;
        }

        /// <summary>
        /// Where a new attribute goes: after the last attribute (or the element name), on a line of its own with the same
        /// indentation when the last attribute stands on a line of its own, else after a space.
        /// </summary>
        private (int At, string Separator) AttributeInsertion(Element element)
        {
            if (element.Attributes.Count == 0) return (element.NameEnd, " ");
            var last = element.Attributes[^1];
            var leading = text.AsSpan(last.LeadingStart, last.Start - last.LeadingStart);
            int newLine = leading.LastIndexOfAny('\r', '\n');
            return newLine < 0 ? (last.End, " ") : (last.End, _newLine + leading[(newLine + 1)..].ToString());
        }

        /// <summary>The element's span, or its whole line when nothing else is on it, so no empty line is left behind.</summary>
        private TextSpan RemovalSpan(int start, int end)
        {
            int lineStart = start;
            while (lineStart > 0 && text[lineStart - 1] is ' ' or '\t') lineStart--;
            if (lineStart > 0 && text[lineStart - 1] is not ('\n' or '\r')) return new(start, end - start);
            int lineEnd = end;
            while (lineEnd < text.Length && text[lineEnd] is ' ' or '\t') lineEnd++;
            if (lineEnd < text.Length && text[lineEnd] is not ('\n' or '\r')) return new(start, end - start);
            if (lineEnd < text.Length && text[lineEnd] == '\r') lineEnd++;
            if (lineEnd < text.Length && text[lineEnd] == '\n') lineEnd++;
            return new(lineStart, lineEnd - lineStart);
        }

        private int FirstNonWhiteSpace(int start, int end)
        {
            for (int i = start; i < end; i++) if (!char.IsWhiteSpace(text[i])) return i;
            return start;
        }

        /// <summary>A run of text as the XML parser reads it: references resolved, CRLF and CR as LF; a CDATA section as written.</summary>
        private string DecodeText(int start, int end, bool cdata)
        {
            if (cdata) return text[(start + 9)..(end - 3)].Replace("\r\n", "\n").Replace('\r', '\n');
            var builder = new StringBuilder(end - start);
            for (int i = start; i < end; i++)
            {
                char c = text[i];
                if (c == '&' && text.IndexOf(';', i, Math.Min(end - i, 12)) is var semi && semi > i && ResxFile.ResolveEntity(text.AsSpan(i + 1, semi - i - 1)) is { } resolved)
                {
                    builder.Append(resolved);
                    i = semi;
                    continue;
                }
                if (c == '\r')
                {
                    if (i + 1 < end && text[i + 1] == '\n') i++;
                    builder.Append('\n');
                    continue;
                }
                builder.Append(c);
            }
            return builder.ToString();
        }

        private (int Line, int Column) Position(int offset)
        {
            int index = _lineStarts.BinarySearch(offset);
            if (index < 0) index = ~index - 1;
            return (index + 1, offset - _lineStarts[index] + 1);
        }

        private static List<int> LineStarts(string text)
        {
            var starts = new List<int> { 0 };
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                    starts.Add(i + 1);
                }
                else if (text[i] == '\n') starts.Add(i + 1);
            }
            return starts;
        }
    }
}
