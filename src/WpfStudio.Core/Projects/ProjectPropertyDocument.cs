using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Core.Projects;

/// <summary>Where the value a project shows for a property comes from, which decides whether it can be changed here.</summary>
public enum PropertySource
{
    /// <summary>Nothing declares it: the SDK or MSBuild default applies.</summary>
    NotSet,
    /// <summary>An unconditioned property group of the project file declares it. Editable in place.</summary>
    Project,
    /// <summary>Only Directory.Build.props declares it. Setting it here adds an override to the project file.</summary>
    Inherited,
    /// <summary>The project file declares it under a condition, usually per configuration. Read-only here.</summary>
    Conditioned,
    /// <summary>The declaration holds markup or comments rather than plain text. Read-only here.</summary>
    Complex,
}

/// <summary>A property as the project declares it: the value, where it comes from, and a note that says why it cannot be edited or what editing does.</summary>
public sealed record ProjectPropertyValue(string Name, string? Value, PropertySource Source, string? Note)
{
    public bool IsEditable => Source is PropertySource.NotSet or PropertySource.Project or PropertySource.Inherited;
    /// <summary>For a value the project declares, what Directory.Build.props sets underneath it: what removing the declaration leaves.</summary>
    public string? InheritedValue { get; init; }
}

/// <summary>Properties that Directory.Build.props, found by walking up from the project, declares without a condition.</summary>
public sealed record InheritedProperties(string Path, IReadOnlyDictionary<string, string> Values)
{
    public static InheritedProperties? Find(string projectDirectory)
    {
        // MSBuild imports the first Directory.Build.props above the project and stops there; what that file imports in turn is not followed here.
        for (var current = new DirectoryInfo(projectDirectory); current != null; current = current.Parent)
        {
            var path = System.IO.Path.Combine(current.FullName, "Directory.Build.props");
            if (!File.Exists(path)) continue;
            try
            {
                return Parse(path, File.ReadAllText(path));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException)
            {
                return null;
            }
        }
        return null;
    }

    public static InheritedProperties Parse(string path, string text)
    {
        var document = XDocument.Parse(text.TrimStart('\uFEFF'));
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in document.Root?.Elements().Where(e => e.Name.LocalName == "PropertyGroup") ?? [])
            foreach (var property in group.Elements())
                if (ProjectPropertyDocument.IsUnconditioned(property)) values[property.Name.LocalName] = property.Value.Trim();
        return new(path, values);
    }
}

/// <summary>
/// Reads and changes the properties a project file declares, editing its text in place: only the characters of the changed
/// element change, so formatting, comments, conditions, line breaks and anything this editor does not understand stay exactly
/// as they were. The document is never written back from a parsed model. Writes go to an unconditioned property group of the
/// project file only; Directory.Build.props and imported files are never changed.
/// </summary>
public sealed class ProjectPropertyDocument
{
    private readonly XDocument _document;
    private readonly int[] _lineStarts;
    private readonly int _bodyOffset;

    private ProjectPropertyDocument(string text, InheritedProperties? inherited)
    {
        Text = text;
        Inherited = inherited;
        // A byte order mark read as a character is not part of the XML; offsets inside the document are shifted past it.
        _bodyOffset = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;
        _document = XDocument.Parse(text[_bodyOffset..], LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        if (_document.Root is not { } root || root.Name.LocalName != "Project") throw new InvalidOperationException("This file is not an MSBuild project: its root element is not <Project>.");
        _lineStarts = LineStarts(text, _bodyOffset);
        IsSdkStyle = root.Attribute("Sdk") != null || root.Elements().Any(e => e.Name.LocalName == "Sdk" || (e.Name.LocalName == "Import" && e.Attribute("Sdk") != null));
        NewLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
    }

    public static ProjectPropertyDocument Parse(string text, InheritedProperties? inherited = null) => new(text, inherited);

    public string Text { get; }
    public InheritedProperties? Inherited { get; }
    /// <summary>False for a legacy project (ToolsVersion, TargetFrameworkVersion), which lists its own files and imports its targets by path.</summary>
    public bool IsSdkStyle { get; }
    private string NewLine { get; }

    /// <summary>True when MSBuild applies the declaration whatever the configuration: no condition on it or its group, and the group sits directly in the project.</summary>
    public static bool IsUnconditioned(XElement property) =>
        property.Parent is { } group && group.Name.LocalName == "PropertyGroup" && group.Parent == group.Document?.Root
        && string.IsNullOrWhiteSpace((string?)property.Attribute("Condition")) && string.IsNullOrWhiteSpace((string?)group.Attribute("Condition"));

    /// <summary>Declarations of a property that evaluation sees statically: in property groups of the project or of Choose/When blocks, not inside targets.</summary>
    private IEnumerable<XElement> Declarations(string name) => _document.Root!.Descendants()
        .Where(e => string.Equals(e.Name.LocalName, name, StringComparison.OrdinalIgnoreCase) && e.Parent?.Name.LocalName == "PropertyGroup"
            && !e.Ancestors().Any(a => a.Name.LocalName == "Target"));

    public ProjectPropertyValue Read(string name)
    {
        XElement? unconditioned = null;
        var conditioned = 0;
        XElement? firstConditioned = null;
        foreach (var declaration in Declarations(name))
        {
            if (IsUnconditioned(declaration)) unconditioned = declaration;
            else
            {
                conditioned++;
                firstConditioned ??= declaration;
            }
        }
        if (conditioned > 0)
            return new(name, (unconditioned ?? firstConditioned)!.Value.Trim(), PropertySource.Conditioned,
                conditioned == 1 && unconditioned == null ? "Set under a condition: edit the project file to change it." : "Differs per configuration: edit the project file to change it.");
        if (unconditioned != null)
            return HasMarkup(unconditioned)
                ? new(name, unconditioned.Value.Trim(), PropertySource.Complex, "Holds comments or markup: edit the project file to change it.")
                : new(name, unconditioned.Value.Trim(), PropertySource.Project, null) { InheritedValue = Inherited?.Values.GetValueOrDefault(name) };
        if (Inherited?.Values.TryGetValue(name, out var inherited) == true)
            return new(name, inherited, PropertySource.Inherited, "Set in Directory.Build.props. A change here overrides it for this project only.");
        return new(name, null, PropertySource.NotSet, null);
    }

    /// <summary>The value this project file declares without a condition, or null when it declares none: what a write changes.</summary>
    public string? ReadDeclared(string name) => Declarations(name).LastOrDefault(IsUnconditioned)?.Value.Trim();

    private static bool HasMarkup(XElement element) => element.Nodes().Any(node => node is not XText || node is XCData);

    /// <summary>
    /// The project text with each property set (null or empty removes the project's own declaration, so the default or
    /// Directory.Build.props value applies again). Properties whose value already matches are left alone.
    /// </summary>
    public string With(IReadOnlyDictionary<string, string?> changes)
    {
        var document = this;
        foreach (var (name, value) in changes) document = Parse(document.Set(name, value), Inherited);
        return document.Text;
    }

    /// <summary>The project text with one property set; see <see cref="With"/>.</summary>
    public string Set(string name, string? value)
    {
        if (!IsValidName(name)) throw new ArgumentException($"'{name}' is not a valid MSBuild property name.", nameof(name));
        value = string.IsNullOrEmpty(value) ? null : value;
        var declared = Declarations(name).Where(IsUnconditioned).ToArray();
        // Removing what the project does not declare changes nothing, whatever else declares it.
        if (value == null && declared.Length == 0) return Text;
        var current = Read(name);
        if (!current.IsEditable) throw new InvalidOperationException($"{name}: {current.Note}");
        if (value == null) return Remove(declared);
        var last = declared.LastOrDefault();
        if (last != null) return last.Value.Trim() == value ? Text : Replace(last, value);
        return Insert(name, value);
    }

    public static bool IsValidName(string name) => name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    private string Replace(XElement element, string value)
    {
        var span = SpanOf(element);
        var escaped = Escape(value);
        if (span.ContentStart < 0)
        {
            // <Name /> becomes <Name>value</Name>, keeping the start tag's attributes as written.
            var startTag = Text[span.Start..span.End].TrimEnd();
            startTag = startTag[..^2].TrimEnd();
            return Text[..span.Start] + startTag + ">" + escaped + "</" + span.QualifiedName + ">" + Text[span.End..];
        }
        return string.Concat(Text.AsSpan(0, span.ContentStart), escaped, Text.AsSpan(span.ContentEnd));
    }

    private string Remove(IReadOnlyList<XElement> elements)
    {
        var text = new StringBuilder(Text);
        foreach (var span in elements.Select(SpanOf).OrderByDescending(span => span.Start))
        {
            int start = span.Start, end = span.End;
            // A declaration alone on its line takes the line with it, so no blank line is left behind.
            var lineStart = Text.LastIndexOfAny(['\n', '\r'], Math.Max(0, start - 1)) + 1;
            if (start == 0) lineStart = 0;
            var lineEnd = end;
            while (lineEnd < Text.Length && Text[lineEnd] is ' ' or '\t') lineEnd++;
            if (IsBlank(lineStart, start) && (lineEnd == Text.Length || Text[lineEnd] is '\r' or '\n'))
            {
                start = lineStart;
                end = lineEnd < Text.Length && Text[lineEnd] == '\r' && lineEnd + 1 < Text.Length && Text[lineEnd + 1] == '\n' ? lineEnd + 2 : Math.Min(Text.Length, lineEnd + 1);
            }
            text.Remove(start, end - start);
        }
        return text.ToString();
    }

    private string Insert(string name, string value)
    {
        var root = _document.Root!;
        var element = $"<{name}>{Escape(value)}</{name}>";
        var group = root.Elements().FirstOrDefault(e => e.Name.LocalName == "PropertyGroup" && string.IsNullOrWhiteSpace((string?)e.Attribute("Condition")) && SpanOf(e).ContentStart >= 0);
        if (group != null)
        {
            var groupSpan = SpanOf(group);
            var groupIndent = IndentOf(groupSpan.Start);
            var children = group.Elements().ToArray();
            if (children.Length > 0)
            {
                var lastSpan = SpanOf(children[^1]);
                var indent = IndentOf(lastSpan.Start) ?? (groupIndent ?? "") + IndentUnit(groupIndent);
                return Text.Insert(lastSpan.End, NewLine + indent + element);
            }
            var childIndent = (groupIndent ?? "") + IndentUnit(groupIndent);
            var inside = Text[groupSpan.ContentStart..groupSpan.ContentEnd];
            // An empty group gets the new line between its tags; one with only whitespace or comments keeps them after the new line.
            var insertion = NewLine + childIndent + element + (inside.Contains('\n') || inside.Contains('\r') ? "" : NewLine + (groupIndent ?? ""));
            return Text.Insert(groupSpan.ContentStart, insertion);
        }
        // No unconditioned group: a new one goes first in the project, where SDK-style and legacy files keep their main properties.
        var rootSpan = SpanOf(root);
        if (rootSpan.ContentStart < 0) throw new InvalidOperationException("The project element is empty; edit the project file to add a property group.");
        var firstChild = root.Elements().FirstOrDefault();
        var rootIndent = IndentOf(rootSpan.Start) ?? "";
        var groupIndentation = firstChild != null ? IndentOf(SpanOf(firstChild).Start) ?? rootIndent + "  " : rootIndent + "  ";
        var unit = groupIndentation.Length > rootIndent.Length ? groupIndentation[rootIndent.Length..] : "  ";
        var block = NewLine + groupIndentation + "<PropertyGroup>" + NewLine + groupIndentation + unit + element + NewLine + groupIndentation + "</PropertyGroup>";
        if (firstChild == null && !Text[rootSpan.ContentStart..rootSpan.ContentEnd].Contains('\n')) block += NewLine + rootIndent;
        return Text.Insert(rootSpan.ContentStart, block);
    }

    private static string IndentUnit(string? indent) => indent?.Contains('\t') == true ? "\t" : "  ";

    /// <summary>The whitespace before <paramref name="position"/> on its line, or null when something else precedes it there.</summary>
    private string? IndentOf(int position)
    {
        var lineStart = position;
        while (lineStart > 0 && Text[lineStart - 1] is not ('\n' or '\r')) lineStart--;
        return IsBlank(lineStart, position) ? Text[lineStart..position] : null;
    }

    private bool IsBlank(int start, int end)
    {
        for (var i = start; i < end; i++) if (Text[i] is not (' ' or '\t' or '\uFEFF')) return false;
        return true;
    }

    private static string Escape(string value) => value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    /// <summary>Where an element is in the text: its whole extent, and its content between the tags (-1 for an empty element written as one tag).</summary>
    private readonly record struct ElementSpan(int Start, int End, int ContentStart, int ContentEnd, string QualifiedName);

    private ElementSpan SpanOf(XElement element)
    {
        var info = (IXmlLineInfo)element;
        if (!info.HasLineInfo()) throw new InvalidOperationException("The project file could not be mapped back to its text.");
        // Line info points at the element's name, one character after its '<'.
        var start = _lineStarts[info.LineNumber - 1] + info.LinePosition - 2;
        if (start < 0 || start >= Text.Length || Text[start] != '<') throw new InvalidOperationException("The project file could not be mapped back to its text.");
        var nameEnd = start + 1;
        while (nameEnd < Text.Length && !char.IsWhiteSpace(Text[nameEnd]) && Text[nameEnd] is not ('/' or '>')) nameEnd++;
        var qualifiedName = Text[(start + 1)..nameEnd];
        // The start tag ends at the first '>' outside an attribute value.
        var position = nameEnd;
        char quote = '\0';
        for (; position < Text.Length; position++)
        {
            var c = Text[position];
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
            }
            else if (c is '"' or '\'') quote = c;
            else if (c == '>') break;
        }
        if (position >= Text.Length) throw new InvalidOperationException("The project file could not be mapped back to its text.");
        if (Text[position - 1] == '/') return new(start, position + 1, -1, -1, qualifiedName);
        var contentStart = position + 1;
        var contentEnd = FindEndTag(element, contentStart, qualifiedName);
        var end = Text.IndexOf('>', contentEnd) + 1;
        return new(start, end, contentStart, contentEnd, qualifiedName);
    }

    /// <summary>The offset of the element's end tag: after its last child, or for an element of text only, the first end tag after its content.</summary>
    private int FindEndTag(XElement element, int contentStart, string qualifiedName)
    {
        var from = contentStart;
        if (element.LastNode is XElement lastChild) from = SpanOf(lastChild).End;
        else if (element.Nodes().Any(node => node is XComment or XCData or XProcessingInstruction))
        {
            // Comments and CDATA may contain "</": step over them.
            foreach (var node in element.Nodes())
            {
                var marker = node switch { XComment => ("<!--", "-->"), XCData => ("<![CDATA[", "]]>"), XProcessingInstruction => ("<?", "?>"), _ => default };
                if (marker == default) continue;
                var open = Text.IndexOf(marker.Item1, from, StringComparison.Ordinal);
                if (open < 0) break;
                from = Text.IndexOf(marker.Item2, open + marker.Item1.Length, StringComparison.Ordinal) + marker.Item2.Length;
            }
        }
        var endTag = Text.IndexOf("</" + qualifiedName, from, StringComparison.Ordinal);
        if (endTag < 0) throw new InvalidOperationException("The project file could not be mapped back to its text.");
        return endTag;
    }

    private static int[] LineStarts(string text, int offset)
    {
        var starts = new List<int> { offset };
        for (var i = offset; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                starts.Add(i + 1);
            }
            else if (text[i] == '\n') starts.Add(i + 1);
        }
        return [.. starts];
    }

    /// <summary>
    /// Null when <paramref name="after"/> differs from <paramref name="before"/> exactly by the intended property values;
    /// otherwise what is wrong. Everything else in the project (other properties, items, imports, conditions, comments) must be
    /// unchanged, so a write that would lose or damage content is caught before it is kept.
    /// </summary>
    public static string? Verify(string before, string after, IReadOnlyDictionary<string, string?> intended)
    {
        ProjectPropertyDocument parsed;
        try
        {
            parsed = Parse(after);
        }
        catch (Exception exception) when (exception is XmlException or InvalidOperationException)
        {
            return "The changed project file is not valid XML: " + exception.Message;
        }
        foreach (var (name, value) in intended)
        {
            var declared = parsed.ReadDeclared(name);
            if (!string.Equals(declared ?? "", value ?? "", StringComparison.Ordinal)) return $"{name} reads back as '{declared}' instead of '{value}'.";
        }
        var original = Fingerprint(Parse(before)._document, intended.Keys);
        var changed = Fingerprint(parsed._document, intended.Keys);
        return original.SequenceEqual(changed, StringComparer.Ordinal) ? null : "The change would alter other parts of the project file.";
    }

    /// <summary>Everything in the project except the declarations being changed and the unconditioned groups that hold them, in document order.</summary>
    private static List<string> Fingerprint(XDocument document, IEnumerable<string> changing)
    {
        var skip = new HashSet<string>(changing, StringComparer.OrdinalIgnoreCase);
        var entries = new List<string>();
        foreach (var node in document.Root!.DescendantNodesAndSelf())
        {
            if (node is XElement element)
            {
                if (IsUnconditioned(element) && skip.Contains(element.Name.LocalName)) continue;
                if (element.Name.LocalName == "PropertyGroup" && element.Parent == document.Root && string.IsNullOrWhiteSpace((string?)element.Attribute("Condition"))) continue;
                if (element.Ancestors().Any(a => IsUnconditioned(a) && skip.Contains(a.Name.LocalName))) continue;
                var attributes = string.Join(" ", element.Attributes().Select(a => a.Name + "=" + a.Value));
                entries.Add(element.Name.LocalName + "[" + attributes + "]" + (element.HasElements ? "" : "=" + element.Value.Trim()) + "@" + element.Ancestors().Count());
            }
            else if (node is XComment comment && !comment.Ancestors().Any(a => IsUnconditioned(a) && skip.Contains(a.Name.LocalName))) entries.Add("<!--" + comment.Value);
        }
        return entries;
    }
}
