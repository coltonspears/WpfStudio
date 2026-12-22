using System.Globalization;
using System.Xml.Linq;
using WpfStudio.Core.Wpf;
using WpfStudio.Core.Wpf.XamlPropertyGrid;
using WpfStudio.Core.Xaml.TemplateCopy;
using PartKind = WpfStudio.Core.Wpf.XamlPropertySourceDocument.PartKind;
using SourceAttribute = WpfStudio.Core.Wpf.XamlPropertySourceDocument.Attribute;
using SourceElement = WpfStudio.Core.Wpf.XamlPropertySourceDocument.Element;

namespace WpfStudio.Core.Xaml;

/// <summary>The elements behind one axis of a read Grid: its <c>&lt;Grid.RowDefinitions&gt;</c> element and definitions, or its short attribute and entries.</summary>
internal sealed class GridEditorAxisSource
{
    public SourceElement? Holder { get; set; }
    public SourceAttribute? Attribute { get; set; }
    public List<SourceElement> Definitions { get; } = [];
    /// <summary>The short form's entries as written, trimmed.</summary>
    public List<string> Entries { get; } = [];
    /// <summary>Whether every definition has its line(s) to itself, so new ones are written as lines and moved ones keep theirs.</summary>
    public bool OwnsLines { get; set; }
}

/// <summary>A Grid read for planning: the public read and the parsed elements it came from.</summary>
internal sealed class GridEditorSource(string text, XamlPropertySourceDocument document, SourceElement element)
{
    public string Text { get; } = text;
    public XamlPropertySourceDocument Document { get; } = document;
    public SourceElement Element { get; } = element;
    public GridEditorAxisSource Rows { get; } = new();
    public GridEditorAxisSource Columns { get; } = new();
    public List<SourceElement> Children { get; } = [];
    public GridEditorGrid Grid { get; set; } = null!;
    public GridEditorAxisSource Axis(GridEditorAxis axis) => axis == GridEditorAxis.Rows ? Rows : Columns;
}

/// <summary>
/// Finds the Grid around the caret and reads its rows, columns and children. A Grid is WPF's (any of its XAML namespaces, with any prefix);
/// other panels are passed over, so a caret deep in a StackPanel inside a Grid finds the Grid.
/// </summary>
public static class GridEditorReader
{
    internal const string Language = TemplateCopyTarget.Language;
    public const string NoGridMessage = "Put the caret in a Grid: in its tag, its rows or columns, or one of its children. Then try again.";
    public const string GoneMessage = "No Grid starts there any more.";

    /// <summary>The innermost Grid whose start tag, property elements or children hold <paramref name="caret"/>, or why there is none.</summary>
    public static GridEditorRead ReadAt(string text, int caret)
    {
        if (!XamlPropertyGridReader.TryParse(text, out var document, out var error)) return new(null, error);
        caret = Math.Clamp(caret, 0, text.Length);
        var grids = document!.Elements.Where(IsGrid).ToArray();
        // Elements are in document order, so the last Grid that holds the caret is the innermost; the caret just after a Grid's end tag is still on it.
        var grid = grids.LastOrDefault(element => element.Start <= caret && caret < element.End) ?? grids.LastOrDefault(element => element.End == caret);
        return grid is null ? new(null, NoGridMessage) : new(Read(text, document, grid, caret).Grid, null);
    }

    /// <summary>The Grid that starts at <paramref name="start"/>, read again; null with a reason when none does.</summary>
    public static GridEditorRead ReadGrid(string text, int start)
    {
        var source = ReadSource(text, start, out var error);
        return new(source?.Grid, source is null ? error : null);
    }

    internal static GridEditorSource? ReadSource(string text, int start, out string? error)
    {
        error = null;
        if (!XamlPropertyGridReader.TryParse(text, out var document, out error)) return null;
        var grid = document!.Elements.FirstOrDefault(element => element.Start == start && IsGrid(element));
        if (grid is null)
        {
            error = GoneMessage;
            return null;
        }
        return Read(text, document, grid, null);
    }

    internal static bool IsGrid(SourceElement element) => element.Xml.Name.LocalName == "Grid" && TemplateCopyTarget.IsPresentationNamespace(element.Xml.Name.NamespaceName);
    internal static bool IsPropertyElement(SourceElement element) => element.Xml.Name.LocalName.Contains('.');

    internal static string Noun(GridEditorAxis axis) => axis == GridEditorAxis.Rows ? "row" : "column";
    internal static string Plural(GridEditorAxis axis) => axis == GridEditorAxis.Rows ? "Rows" : "Columns";
    internal static string SizeName(GridEditorAxis axis) => axis == GridEditorAxis.Rows ? "Height" : "Width";
    internal static string DefinitionName(GridEditorAxis axis) => axis == GridEditorAxis.Rows ? "RowDefinition" : "ColumnDefinition";
    internal static string PropertyName(GridEditorAxis axis) => axis == GridEditorAxis.Rows ? "RowDefinitions" : "ColumnDefinitions";

    private static GridEditorSource Read(string text, XamlPropertySourceDocument document, SourceElement element, int? caret)
    {
        var source = new GridEditorSource(text, document, element);
        var rows = ReadAxis(text, element, GridEditorAxis.Rows, source.Rows);
        var columns = ReadAxis(text, element, GridEditorAxis.Columns, source.Columns);
        var lines = GridEditorText.LineStarts(text);
        var children = new List<GridEditorChild>();
        foreach (var child in element.Children.Where(child => !IsPropertyElement(child)))
        {
            source.Children.Add(child);
            var line = GridEditorText.LineOf(lines, child.Start);
            children.Add(new(child.Start, child.End, child.Name, LabelOf(child, line), line, ReadPlacement(child, "Row"), ReadPlacement(child, "Column")));
        }

        int? caretRow = null, caretColumn = null;
        if (caret is { } at)
        {
            static int? Holding(List<SourceElement> definitions, int at)
            {
                for (var i = definitions.Count - 1; i >= 0; i--)
                    if (definitions[i].Start <= at && at <= definitions[i].End) return i;
                return null;
            }
            caretRow = Holding(source.Rows.Definitions, at);
            caretColumn = Holding(source.Columns.Definitions, at);
            if (caretRow is null && caretColumn is null && children.LastOrDefault(child => child.Start <= at && at <= child.End) is { } holder)
            {
                if (holder.Row.IsKnown) caretRow = holder.Row.Effective(rows.Count).Index;
                if (holder.Column.IsKnown) caretColumn = holder.Column.Effective(columns.Count).Index;
            }
        }

        var xName = element.Xml.Attribute(XName.Get("Name", Language))?.Value ?? element.Xml.Attribute("Name")?.Value;
        source.Grid = new GridEditorGrid(element.Start, element.End, element.Name, xName, GridEditorText.LineOf(lines, element.Start),
            text[element.Start..element.StartTagEnd], text[element.Start..element.End], rows, columns, children, SharedSizeGroups(document), caretRow, caretColumn);
        return source;
    }

    private static GridEditorDefinitions ReadAxis(string text, SourceElement grid, GridEditorAxis axis, GridEditorAxisSource into)
    {
        GridEditorDefinition[] implicitOne = [new(0, GridEditorSize.OneStar, IsImplicit: true)];
        var plural = Plural(axis);
        var holders = grid.Children.Where(child => child.Xml.Name.LocalName == "Grid." + PropertyName(axis) && child.Xml.Name.Namespace == grid.Xml.Name.Namespace).ToArray();
        var attribute = grid.Attributes.FirstOrDefault(candidate => !candidate.Xml.IsNamespaceDeclaration && candidate.Xml.Name == XName.Get(PropertyName(axis)));
        if (holders.Length + (attribute is null ? 0 : 1) > 1)
            return new(axis, attribute is null ? GridEditorForm.Elements : GridEditorForm.Attribute, implicitOne, $"{plural} are set more than once. Keep one, then try again.");

        if (attribute is not null)
        {
            into.Attribute = attribute;
            var value = attribute.Xml.Value;
            if (XamlPropertyGridValues.IsMarkup(value)) return new(axis, GridEditorForm.Attribute, implicitOne, $"{plural} are set by {value}. Change them in the XAML.");
            var entries = value.Split(',').Select(entry => entry.Trim()).ToArray();
            if (entries.Any(entry => entry.Length == 0)) return new(axis, GridEditorForm.Attribute, implicitOne, $"{plural} are written as \"{value}\", which has an empty entry. Fix it, then try again.");
            into.Entries.AddRange(entries);
            return new(axis, GridEditorForm.Attribute, [.. entries.Select((entry, index) => new GridEditorDefinition(index, GridEditorSize.Parse(entry)))]);
        }
        if (holders.Length == 0) return new(axis, GridEditorForm.None, implicitOne);

        var holder = into.Holder = holders[0];
        string? problem = null;
        var definitions = new List<GridEditorDefinition>();
        foreach (var part in holder.Parts)
        {
            if (part.Kind == PartKind.CData || part.Kind == PartKind.Text && !text.AsSpan(part.Start, part.End - part.Start).IsWhiteSpace())
                problem ??= $"{plural} hold text as well as definitions. Remove it, then try again.";
            if (part.Child is not { } child) continue;
            if (child.Xml.Name.LocalName != DefinitionName(axis) || !TemplateCopyTarget.IsPresentationNamespace(child.Xml.Name.NamespaceName))
            {
                problem ??= $"{plural} include {child.Name}, which this form cannot edit. Change them in the XAML.";
                continue;
            }
            into.Definitions.Add(child);
            definitions.Add(ReadDefinition(child, definitions.Count, axis));
        }
        into.OwnsLines = into.Definitions.Count > 0 && OwnLines(text, holder, into.Definitions);
        if (problem is null && into.Definitions.Count > 1 && !into.OwnsLines)
            for (var i = 1; i < into.Definitions.Count && problem is null; i++)
                if (!text.AsSpan(into.Definitions[i - 1].End, into.Definitions[i].Start - into.Definitions[i - 1].End).IsWhiteSpace())
                    problem = $"{plural} share a line with a comment. Put each {DefinitionName(axis)} on its own line, then try again.";
        return new(axis, GridEditorForm.Elements, definitions.Count == 0 ? implicitOne : definitions, problem);
    }

    private static GridEditorDefinition ReadDefinition(SourceElement element, int index, GridEditorAxis axis)
    {
        string? Value(string name) => element.Xml.Attribute(name)?.Value;
        var size = SizeName(axis);
        var name = element.Xml.Attribute(XName.Get("Name", Language))?.Value ?? Value("Name");
        var problem = element.Children.Any() ? "It is set with element syntax. Change it in the XAML." : null;
        return new(index, GridEditorSize.Parse(Value(size)), Value("Min" + size), Value("Max" + size), Value("SharedSizeGroup"), name, Problem: problem);
    }

    /// <summary>
    /// Whether each definition starts its own line and has the rest of it to itself (a trailing comment is allowed), with neither the holder's start
    /// tag nor its end tag on those lines.
    /// </summary>
    internal static bool OwnLines(string text, SourceElement holder, IReadOnlyList<SourceElement> definitions)
    {
        var previousEnd = holder.StartTagEnd;
        foreach (var definition in definitions)
        {
            var lineStart = GridEditorText.LineStart(text, definition.Start);
            if (lineStart < previousEnd || !GridEditorText.IsBlank(text, lineStart, definition.Start)) return false;
            var lineEnd = GridEditorText.LineEnd(text, definition.End);
            if (lineEnd > holder.CloseTagStart || !GridEditorText.IsTrivia(text, definition.End, lineEnd)) return false;
            previousEnd = GridEditorText.NextLineStart(text, definition.End);
        }
        return true;
    }

    /// <summary>
    /// <c>Grid.Row</c> and <c>Grid.RowSpan</c> (or the column pair) as attributes: unprefixed where WPF's namespace is the default one, else with the
    /// prefix bound to it. A binding, a resource or text that is not a whole number is reported and left alone, as is element syntax.
    /// </summary>
    private static GridEditorPlacement ReadPlacement(SourceElement child, string member)
    {
        var index = AttachedAttribute(child, "Grid." + member);
        var span = AttachedAttribute(child, "Grid." + member + "Span");
        var noun = member.ToLowerInvariant();
        if (child.Children.Any(element => element.Xml.Name.LocalName is var local && (local == "Grid." + member || local == "Grid." + member + "Span")
            && TemplateCopyTarget.IsPresentationNamespace(element.Xml.Name.NamespaceName)))
            return GridEditorPlacement.Default with { Problem = $"its {noun} is set with element syntax" };
        string? problem = null;
        var indexValue = Number(index, 0, $"its {noun}", ref problem);
        var spanValue = Number(span, 1, $"its {noun} span", ref problem);
        return new(indexValue, spanValue, index is not null, span is not null, problem);
    }

    private static int Number(SourceAttribute? attribute, int minimum, string what, ref string? problem)
    {
        if (attribute is null) return minimum;
        var value = attribute.Xml.Value;
        if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number >= minimum) return number;
        problem ??= XamlPropertyGridValues.IsMarkup(value) ? $"{what} is set by {value}" : $"{what} \"{value}\" is not a whole number of {(minimum == 0 ? "0 or more" : "1 or more")}";
        return minimum;
    }

    internal static SourceAttribute? AttachedAttribute(SourceElement element, string name) => element.Attributes.FirstOrDefault(attribute =>
        !attribute.Xml.IsNamespaceDeclaration && attribute.Xml.Name.LocalName == name
        && TemplateCopyTarget.IsPresentationNamespace(attribute.Xml.Name.Namespace == XNamespace.None ? element.Xml.GetDefaultNamespace().NamespaceName : attribute.Xml.Name.NamespaceName));

    /// <summary>How a report names a child: <c>Button "Save"</c> from its text, <c>Button SaveButton</c> from its name, else <c>Button on line 12</c>.</summary>
    private static string LabelOf(SourceElement child, int line)
    {
        var local = child.Xml.Name.LocalName;
        foreach (var member in (string[])["Content", "Text", "Header", "Title"])
            if (Shown(child.Xml.Attribute(member)?.Value) is { } shown) return $"{local} \"{shown}\"";
        if (!child.Xml.HasElements && Shown(child.Xml.Value) is { } content) return $"{local} \"{content}\"";
        var name = child.Xml.Attribute(XName.Get("Name", Language))?.Value ?? child.Xml.Attribute("Name")?.Value;
        return name is { Length: > 0 } ? $"{local} {name}" : $"{local} on line {line}";

        static string? Shown(string? value)
        {
            if (value is null || XamlPropertyGridValues.IsMarkup(value)) return null;
            if (value.StartsWith("{}", StringComparison.Ordinal)) value = value[2..];
            value = string.Join(' ', value.Split((char[])[' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
            return value.Length == 0 ? null : value.Length <= 30 ? value : value[..29] + "…";
        }
    }

    /// <summary>The shared size groups the file's rows and columns already use, for the form's dropdown.</summary>
    private static IReadOnlyList<string> SharedSizeGroups(XamlPropertySourceDocument document) =>
        [.. document.Elements.Select(element => element.Xml.Attribute("SharedSizeGroup")?.Value)
            .OfType<string>().Where(group => group.Length > 0 && !XamlPropertyGridValues.IsMarkup(group))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase).Take(200)];
}

/// <summary>Line arithmetic on XAML text: line starts and ends with any line break, blank runs, and the file's line break and indentation.</summary>
internal static class GridEditorText
{
    public static int LineStart(string text, int offset)
    {
        while (offset > 0 && text[offset - 1] is not ('\n' or '\r')) offset--;
        return offset;
    }

    public static int LineEnd(string text, int offset)
    {
        while (offset < text.Length && text[offset] is not ('\n' or '\r')) offset++;
        return offset;
    }

    /// <summary>The start of the line after the one holding <paramref name="offset"/>; the end of the text on the last line.</summary>
    public static int NextLineStart(string text, int offset)
    {
        var end = LineEnd(text, offset);
        if (end >= text.Length) return text.Length;
        return text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? end + 2 : end + 1;
    }

    /// <summary>Spaces and tabs only between <paramref name="start"/> and <paramref name="end"/> (no line break).</summary>
    public static bool IsBlank(string text, int start, int end)
    {
        for (var i = start; i < end; i++)
            if (text[i] is not (' ' or '\t')) return false;
        return true;
    }

    /// <summary>Only spaces, tabs and complete comments between <paramref name="start"/> and <paramref name="end"/>.</summary>
    public static bool IsTrivia(string text, int start, int end)
    {
        var i = start;
        while (i < end)
        {
            if (text[i] is ' ' or '\t')
            {
                i++;
                continue;
            }
            if (!text.AsSpan(i, end - i).StartsWith("<!--")) return false;
            var close = text.IndexOf("-->", i + 4, StringComparison.Ordinal);
            if (close < 0 || close + 3 > end) return false;
            i = close + 3;
        }
        return true;
    }

    public static bool StartsLine(string text, int offset) => IsBlank(text, LineStart(text, offset), offset);
    public static bool EndsLine(string text, int offset) => IsBlank(text, offset, LineEnd(text, offset));

    /// <summary>The spaces and tabs that start the line holding <paramref name="offset"/>.</summary>
    public static string Indentation(string text, int offset)
    {
        var start = LineStart(text, offset);
        var i = start;
        while (i < text.Length && text[i] is ' ' or '\t') i++;
        return text[start..i];
    }

    /// <summary>The file's line break: the first one in it, else the platform's.</summary>
    public static string Newline(string text)
    {
        var i = text.AsSpan().IndexOfAny('\r', '\n');
        if (i < 0) return Environment.NewLine;
        return text[i] == '\n' ? "\n" : i + 1 < text.Length && text[i + 1] == '\n' ? "\r\n" : "\r";
    }

    /// <summary>One level of indentation as the file writes it: the step from an element to its first child that each start a line; else four spaces.</summary>
    public static string IndentUnit(string text, XamlPropertySourceDocument document)
    {
        foreach (var element in document.Elements)
        {
            if (element.Parent is not { } parent || !StartsLine(text, element.Start) || !StartsLine(text, parent.Start)) continue;
            string outer = Indentation(text, parent.Start), inner = Indentation(text, element.Start);
            if (inner.Length > outer.Length && inner.StartsWith(outer, StringComparison.Ordinal)) return inner[outer.Length..];
        }
        return "    ";
    }

    public static int[] LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            if (text[i] is '\n' or '\r') starts.Add(i + 1);
        }
        return [.. starts];
    }

    /// <summary>The 1-based line of <paramref name="offset"/>, given <see cref="LineStarts"/>.</summary>
    public static int LineOf(int[] starts, int offset)
    {
        var index = Array.BinarySearch(starts, offset);
        return (index >= 0 ? index : ~index - 1) + 1;
    }

    /// <summary>The lines of <paramref name="text"/>, each with its line break.</summary>
    public static List<string> Lines(string text)
    {
        var lines = new List<string>();
        var start = 0;
        while (start < text.Length)
        {
            var next = NextLineStart(text, start);
            lines.Add(text[start..next]);
            start = next;
        }
        return lines;
    }
}
