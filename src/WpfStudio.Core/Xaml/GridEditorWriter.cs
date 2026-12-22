using System.Text;
using System.Xml.Linq;
using WpfStudio.Core.Text;
using WpfStudio.Core.Wpf.XamlPropertyGrid;
using SourceAttribute = WpfStudio.Core.Wpf.XamlPropertySourceDocument.Attribute;
using SourceElement = WpfStudio.Core.Wpf.XamlPropertySourceDocument.Element;

namespace WpfStudio.Core.Xaml;

/// <summary>
/// The edits of one plan as they are collected, with what the file's own style says about writing new text: its line break, one level of
/// indentation, the Grid's prefix, the quote and how an empty element is closed.
/// </summary>
internal sealed class GridEditorWriting
{
    public GridEditorWriting(GridEditorSource source)
    {
        Source = source;
        Text = source.Text;
        Newline = GridEditorText.Newline(Text);
        Unit = GridEditorText.IndentUnit(Text, source.Document);
        var name = source.Element.Name;
        Prefix = name.Contains(':') ? name[..(name.IndexOf(':') + 1)] : "";
        Quote = GridEditorAttributes.PreferredQuote(source.Element);
        // Written like the definitions already there: "<RowDefinition />" or "<RowDefinition/>".
        var sample = source.Rows.Definitions.Concat(source.Columns.Definitions).FirstOrDefault(element => element.End == element.StartTagEnd);
        SelfClose = sample is not null && sample.CloseMarkerStart > 0 && !char.IsWhiteSpace(Text[sample.CloseMarkerStart - 1]) ? "/>" : " />";
    }

    public GridEditorSource Source { get; }
    public string Text { get; }
    public string Newline { get; }
    public string Unit { get; }
    public string Prefix { get; }
    public char Quote { get; }
    public string SelfClose { get; }
    public List<TextReplacement> Edits { get; } = [];
    public List<GridEditorDiffLine> Diff { get; } = [];
    public List<string> Notes { get; } = [];

    public void AddDiff(GridEditorAxis axis, bool added, string line)
    {
        var shown = line.Trim();
        if (shown.Length > 0) Diff.Add(new(axis, added, shown));
    }

    /// <summary>
    /// Replaces <c>[start, end)</c> with <paramref name="replacement"/> by the lines that differ only, so that every other line keeps its exact text,
    /// and lists the lines taken away and added for the preview.
    /// </summary>
    public void Region(GridEditorAxis axis, int start, int end, string replacement)
    {
        var old = Text[start..end];
        if (old == replacement) return;
        var a = GridEditorText.Lines(old);
        var b = GridEditorText.Lines(replacement);
        int prefix = 0, suffix = 0;
        while (prefix < a.Count && prefix < b.Count && a[prefix] == b[prefix]) prefix++;
        while (suffix < a.Count - prefix && suffix < b.Count - prefix && a[a.Count - 1 - suffix] == b[b.Count - 1 - suffix]) suffix++;
        int n = a.Count - prefix - suffix, m = b.Count - prefix - suffix;
        var common = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                common[i, j] = a[prefix + i] == b[prefix + j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);

        var offset = start;
        for (var i = 0; i < prefix; i++) offset += a[i].Length;
        int x = 0, y = 0, hunk = -1, removedLength = 0;
        var removed = new List<string>();
        var added = new List<string>();
        void Flush()
        {
            if (hunk < 0) return;
            Edits.Add(new(hunk, removedLength, string.Concat(added)));
            foreach (var line in removed) AddDiff(axis, false, line);
            foreach (var line in added) AddDiff(axis, true, line);
            hunk = -1;
            removedLength = 0;
            removed.Clear();
            added.Clear();
        }
        while (x < n || y < m)
        {
            if (x < n && y < m && a[prefix + x] == b[prefix + y])
            {
                Flush();
                offset += a[prefix + x].Length;
                x++;
                y++;
                continue;
            }
            if (hunk < 0) hunk = offset;
            if (y < m && (x == n || common[x, y + 1] >= common[x + 1, y])) added.Add(b[prefix + y++]);
            else
            {
                removed.Add(a[prefix + x]);
                removedLength += a[prefix + x].Length;
                offset += a[prefix + x].Length;
                x++;
            }
        }
        Flush();
    }
}

/// <summary>Attribute edits inside one start tag: a value replaced, an attribute removed, new ones added after the last one in the tag's own layout.</summary>
internal static class GridEditorAttributes
{
    public static SourceAttribute? Find(SourceElement element, string name)
        => element.Attributes.FirstOrDefault(attribute => !attribute.Xml.IsNamespaceDeclaration && attribute.Xml.Name == XName.Get(name));

    /// <summary>
    /// The edits that give each named attribute its value (null removes it). <c>Existing</c> is the attribute as written, or null when it is
    /// not; <c>Name</c> is how a new one is spelled.
    /// </summary>
    public static List<TextReplacement> Edits(string text, SourceElement element, IEnumerable<(string Name, SourceAttribute? Existing, string? Value)> changes, char quote)
    {
        var edits = new List<TextReplacement>();
        var (at, separator) = Insertion(element, text);
        var added = new StringBuilder();
        foreach (var (name, existing, value) in changes)
        {
            if (existing is not null && value is null) edits.Add(new(existing.LeadingStart, existing.End - existing.LeadingStart, ""));
            else if (existing is not null) edits.Add(new(existing.ValueStart, existing.ValueEnd - existing.ValueStart, XamlPropertyGridValues.Escape(value!, existing.Quote)));
            else if (value is not null) added.Append(separator).Append(name).Append('=').Append(quote).Append(XamlPropertyGridValues.Escape(value, quote)).Append(quote);
        }
        if (added.Length > 0) edits.Add(new(at, 0, added.ToString()));
        return edits;
    }

    /// <summary>The quote the nearest start tag with attributes uses, else a double quote.</summary>
    public static char PreferredQuote(SourceElement element)
    {
        for (var current = element; current is not null; current = current.Parent)
            if (current.Attributes.LastOrDefault() is { } attribute) return attribute.Quote;
        return '"';
    }

    /// <summary>Where a new attribute goes and what comes before it: a space, or the line break and indentation of the last attribute that starts a line.</summary>
    private static (int Start, string Separator) Insertion(SourceElement element, string text)
    {
        var start = element.Attributes.LastOrDefault()?.End ?? element.NameEnd;
        var multiline = element.Attributes.LastOrDefault(attribute => text.AsSpan(attribute.LeadingStart, attribute.Start - attribute.LeadingStart).ContainsAny('\r', '\n'));
        if (multiline is null) return (start, " ");
        var trivia = text[multiline.LeadingStart..multiline.Start];
        var lastNewline = trivia.LastIndexOfAny(['\r', '\n']);
        var newlineStart = lastNewline > 0 && trivia[lastNewline] == '\n' && trivia[lastNewline - 1] == '\r' ? lastNewline - 1 : lastNewline;
        return (start, trivia[newlineStart..]);
    }
}

/// <summary>
/// Writes a Grid's row and column definitions in the form the file uses. Definitions that keep their place keep their text; one that moves takes its
/// own line (indentation and trailing comment included) with it; only changed values are written, the default <c>*</c> as no attribute at all.
/// </summary>
internal static class GridEditorDefinitionWriter
{
    private static readonly GridEditorAxis[] Axes = [GridEditorAxis.Rows, GridEditorAxis.Columns];

    public static string? Normalized(string? value) => string.IsNullOrEmpty(value) ? null : value;

    public static bool SameValues(GridEditorDefinition original, GridEditorLine line) => line.Size == original.Size
        && Normalized(line.Min) == Normalized(original.Min) && Normalized(line.Max) == Normalized(original.Max)
        && Normalized(line.SharedSizeGroup) == Normalized(original.SharedSizeGroup);

    /// <summary>The same definitions in the same order with the same values.</summary>
    public static bool IsUnchanged(GridEditorDefinitions definitions, IReadOnlyList<GridEditorLine> lines)
    {
        if (lines.Count != definitions.Count) return false;
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].Original != i || !SameValues(definitions.Items[i], lines[i])) return false;
        return true;
    }

    /// <summary>Whether the short attribute can hold these lines: sizes only, none of them markup.</summary>
    private static bool FitsShortForm(IReadOnlyList<GridEditorLine> lines) => lines.All(line => Normalized(line.Min) is null && Normalized(line.Max) is null
        && Normalized(line.SharedSizeGroup) is null && !(line.Size.Kind == GridEditorSizeKind.AsWritten && XamlPropertyGridValues.IsMarkup(line.Size.Written)));

    public static void Write(GridEditorWriting writing, GridEditorChange change)
    {
        var grid = writing.Source.Grid;
        var changed = Axes.ToDictionary(axis => axis, axis => !IsUnchanged(grid.Definitions(axis), change.Lines(axis)));
        var forms = Axes.ToDictionary(axis => axis, axis => grid.Definitions(axis).Form switch
        {
            _ when !changed[axis] => grid.Definitions(axis).Form,
            GridEditorForm.Attribute => FitsShortForm(change.Lines(axis)) ? GridEditorForm.Attribute : GridEditorForm.Elements,
            var form => form,
        });
        // A Grid that declared none of these follows the form its other definitions end up in.
        foreach (var axis in Axes)
            if (changed[axis] && grid.Definitions(axis).Form == GridEditorForm.None)
                forms[axis] = forms[Other(axis)] == GridEditorForm.Attribute && FitsShortForm(change.Lines(axis)) ? GridEditorForm.Attribute : GridEditorForm.Elements;

        var created = new List<GridEditorAxis>();
        foreach (var axis in Axes)
        {
            if (!changed[axis]) continue;
            var lines = change.Lines(axis);
            switch (grid.Definitions(axis).Form, forms[axis])
            {
                case (GridEditorForm.Elements, _):
                    RewriteHolder(writing, axis, lines);
                    break;
                case (GridEditorForm.Attribute, GridEditorForm.Attribute):
                    RewriteAttribute(writing, axis, lines);
                    break;
                case (GridEditorForm.Attribute, _):
                    var attribute = writing.Source.Axis(axis).Attribute!;
                    writing.Edits.Add(new(attribute.LeadingStart, attribute.End - attribute.LeadingStart, ""));
                    writing.AddDiff(axis, false, writing.Text[attribute.Start..attribute.End]);
                    writing.Notes.Add($"{GridEditorReader.Plural(axis)} are now written as <{writing.Prefix}Grid.{GridEditorReader.PropertyName(axis)}>: the short form cannot hold a minimum, a maximum or a shared size group.");
                    created.Add(axis);
                    break;
                case (GridEditorForm.None, GridEditorForm.Attribute):
                    InsertAttribute(writing, axis, lines);
                    break;
                default:
                    created.Add(axis);
                    break;
            }
        }
        if (created.Count > 0) CreateHolders(writing, created, change);
    }

    private static GridEditorAxis Other(GridEditorAxis axis) => axis == GridEditorAxis.Rows ? GridEditorAxis.Columns : GridEditorAxis.Rows;

    /// <summary>A new definition: <c>&lt;RowDefinition Height="Auto" MinHeight="20" /&gt;</c>, with the Grid's prefix.</summary>
    private static string NewElement(GridEditorWriting writing, GridEditorAxis axis, GridEditorLine line)
    {
        var size = GridEditorReader.SizeName(axis);
        var quote = writing.Quote;
        var builder = new StringBuilder("<").Append(writing.Prefix).Append(GridEditorReader.DefinitionName(axis));
        void Add(string name, string? value)
        {
            if (Normalized(value) is { } written) builder.Append(' ').Append(name).Append('=').Append(quote).Append(XamlPropertyGridValues.Escape(written, quote)).Append(quote);
        }
        Add(size, line.Size.IsDefault ? null : line.Size.Format());
        Add("Min" + size, line.Min);
        Add("Max" + size, line.Max);
        Add("SharedSizeGroup", line.SharedSizeGroup);
        return builder.Append(writing.SelfClose).ToString();
    }

    /// <summary>An existing definition's element with only its changed attributes rewritten.</summary>
    private static string EditedElement(GridEditorWriting writing, GridEditorAxis axis, SourceElement element, GridEditorDefinition original, GridEditorLine line)
    {
        var size = GridEditorReader.SizeName(axis);
        var changes = new List<(string, SourceAttribute?, string?)>();
        void Change(string name, string? before, string? after)
        {
            if (Normalized(before) != Normalized(after)) changes.Add((name, GridEditorAttributes.Find(element, name), Normalized(after)));
        }
        if (line.Size != original.Size) changes.Add((size, GridEditorAttributes.Find(element, size), line.Size.IsDefault ? null : line.Size.Format()));
        Change("Min" + size, original.Min, line.Min);
        Change("Max" + size, original.Max, line.Max);
        Change("SharedSizeGroup", original.SharedSizeGroup, line.SharedSizeGroup);
        var text = writing.Text[element.Start..element.End];
        if (changes.Count == 0) return text;
        var edits = GridEditorAttributes.Edits(writing.Text, element, changes, writing.Quote);
        return WhitespaceCleanup.Apply(text, [.. edits.Select(edit => edit with { Start = edit.Start - element.Start })]);
    }

    /// <summary>The original indexes that stay where they are: the longest run of them the new order keeps in order.</summary>
    private static HashSet<int> Anchors(IReadOnlyList<GridEditorLine> lines, int count)
    {
        var sequence = lines.Select(line => line.Original).OfType<int>().Where(original => original < count).ToArray();
        var length = new int[sequence.Length];
        var previous = new int[sequence.Length];
        var best = -1;
        for (var i = 0; i < sequence.Length; i++)
        {
            length[i] = 1;
            previous[i] = -1;
            for (var j = 0; j < i; j++)
                if (sequence[j] < sequence[i] && length[j] + 1 > length[i])
                {
                    length[i] = length[j] + 1;
                    previous[i] = j;
                }
            if (best < 0 || length[i] > length[best]) best = i;
        }
        var anchors = new HashSet<int>();
        for (var i = best; i >= 0; i = previous[i]) anchors.Add(sequence[i]);
        return anchors;
    }

    /// <summary>Rewrites the inside of an existing <c>&lt;Grid.RowDefinitions&gt;</c> element.</summary>
    private static void RewriteHolder(GridEditorWriting writing, GridEditorAxis axis, IReadOnlyList<GridEditorLine> lines)
    {
        var source = writing.Source.Axis(axis);
        var holder = source.Holder!;
        var definitions = source.Definitions;
        var originals = writing.Source.Grid.Definitions(axis).Items;
        var text = writing.Text;
        string Item(GridEditorLine line) => line.Original is { } original && original < definitions.Count
            ? EditedElement(writing, axis, definitions[original], originals[original], line) : NewElement(writing, axis, line);

        if (definitions.Count == 0)
        {
            if (holder.End == holder.StartTagEnd)
            {
                // <Grid.RowDefinitions /> becomes the whole element.
                var ownsLine = GridEditorText.StartsLine(text, holder.Start) && GridEditorText.EndsLine(text, holder.End);
                if (ownsLine)
                    writing.Region(axis, GridEditorText.LineStart(text, holder.Start), GridEditorText.NextLineStart(text, holder.End),
                        HolderLines(writing, axis, GridEditorText.Indentation(text, holder.Start), lines.Select(line => NewElement(writing, axis, line))));
                else writing.Region(axis, holder.Start, holder.End, HolderInline(writing, axis, lines.Select(line => NewElement(writing, axis, line))));
                return;
            }
            var inner = text[holder.StartTagEnd..holder.CloseTagStart];
            string replacement;
            if (inner.AsSpan().ContainsAny('\r', '\n'))
            {
                var indent = GridEditorText.StartsLine(text, holder.Start) ? GridEditorText.Indentation(text, holder.Start) : ChildIndent(writing);
                var close = GridEditorText.StartsLine(text, holder.CloseTagStart) ? GridEditorText.Indentation(text, holder.CloseTagStart) : indent;
                replacement = inner.TrimEnd() + string.Concat(lines.Select(line => writing.Newline + indent + writing.Unit + Item(line))) + writing.Newline + close;
            }
            else replacement = inner + string.Concat(lines.Select(Item));
            writing.Region(axis, holder.StartTagEnd, holder.CloseTagStart, replacement);
            return;
        }

        if (!source.OwnsLines)
        {
            // Inline: the definitions share lines, separated by whitespace only (the reader refuses comments between them).
            var head = text[holder.StartTagEnd..definitions[0].Start];
            var tail = text[definitions[^1].End..holder.CloseTagStart];
            var separator = definitions.Count > 1 ? text[definitions[0].End..definitions[1].Start] : head[head.TrimEnd().Length..];
            writing.Region(axis, holder.StartTagEnd, holder.CloseTagStart, head + string.Join(separator, lines.Select(Item)) + tail);
            return;
        }

        // One per line: lines of comments and blank lines stay where they are, kept definitions keep their place, the others are written as lines.
        var units = definitions.Select(definition => (Start: GridEditorText.LineStart(text, definition.Start), End: GridEditorText.NextLineStart(text, definition.End))).ToArray();
        var indentation = GridEditorText.Indentation(text, definitions[0].Start);
        string Unit(int original, GridEditorLine line) => text[units[original].Start..definitions[original].Start] + Item(line) + text[definitions[original].End..units[original].End];
        string Line(GridEditorLine line) => line.Original is { } original && original < definitions.Count ? Unit(original, line) : indentation + Item(line) + writing.Newline;
        var anchors = Anchors(lines, definitions.Count);
        var output = new StringBuilder();
        var next = 0;
        var position = holder.StartTagEnd;
        for (var i = 0; i < definitions.Count; i++)
        {
            output.Append(text, position, units[i].Start - position);
            if (anchors.Contains(i))
            {
                while (lines[next].Original != i) output.Append(Line(lines[next++]));
                output.Append(Unit(i, lines[next++]));
            }
            else if (anchors.Count == 0 && i == 0) while (next < lines.Count) output.Append(Line(lines[next++]));
            if (i == definitions.Count - 1) while (next < lines.Count) output.Append(Line(lines[next++]));
            position = units[i].End;
        }
        output.Append(text, position, holder.CloseTagStart - position);
        writing.Region(axis, holder.StartTagEnd, holder.CloseTagStart, output.ToString());
    }

    private static string ShortValue(IReadOnlyList<GridEditorLine> lines, IReadOnlyList<string> entries, IReadOnlyList<GridEditorDefinition> originals, string separator)
        => string.Join(separator, lines.Select(line => line.Original is { } original && original < entries.Count && line.Size == originals[original].Size ? entries[original] : line.Size.Format()));

    /// <summary><c>RowDefinitions="Auto,*"</c> rewritten in place; entries whose size is unchanged keep their text.</summary>
    private static void RewriteAttribute(GridEditorWriting writing, GridEditorAxis axis, IReadOnlyList<GridEditorLine> lines)
    {
        var source = writing.Source.Axis(axis);
        var attribute = source.Attribute!;
        var written = writing.Text[attribute.ValueStart..attribute.ValueEnd];
        var value = ShortValue(lines, source.Entries, writing.Source.Grid.Definitions(axis).Items, written.Contains(", ", StringComparison.Ordinal) ? ", " : ",");
        var escaped = XamlPropertyGridValues.Escape(value, attribute.Quote);
        if (escaped == written) return;
        writing.Edits.Add(new(attribute.ValueStart, attribute.ValueEnd - attribute.ValueStart, escaped));
        writing.AddDiff(axis, false, writing.Text[attribute.Start..attribute.End]);
        writing.AddDiff(axis, true, writing.Text[attribute.Start..attribute.ValueStart] + escaped + attribute.Quote);
    }

    /// <summary>A Grid that declared none of these, beside the other definitions' short attribute: the new one is short too.</summary>
    private static void InsertAttribute(GridEditorWriting writing, GridEditorAxis axis, IReadOnlyList<GridEditorLine> lines)
    {
        var other = writing.Source.Axis(Other(axis)).Attribute;
        var separator = other is not null && writing.Text[other.ValueStart..other.ValueEnd].Contains(", ", StringComparison.Ordinal) ? ", " : ",";
        var value = string.Join(separator, lines.Select(line => line.Size.Format()));
        var edits = GridEditorAttributes.Edits(writing.Text, writing.Source.Element, [(GridEditorReader.PropertyName(axis), null, value)], writing.Quote);
        writing.Edits.AddRange(edits);
        writing.AddDiff(axis, true, GridEditorReader.PropertyName(axis) + "=" + writing.Quote + XamlPropertyGridValues.Escape(value, writing.Quote) + writing.Quote);
    }

    private static string HolderName(GridEditorWriting writing, GridEditorAxis axis) => writing.Prefix + "Grid." + GridEditorReader.PropertyName(axis);

    private static string HolderLines(GridEditorWriting writing, GridEditorAxis axis, string indent, IEnumerable<string> items)
    {
        var builder = new StringBuilder(indent).Append('<').Append(HolderName(writing, axis)).Append('>').Append(writing.Newline);
        foreach (var item in items) builder.Append(indent).Append(writing.Unit).Append(item).Append(writing.Newline);
        return builder.Append(indent).Append("</").Append(HolderName(writing, axis)).Append('>').Append(writing.Newline).ToString();
    }

    private static string HolderInline(GridEditorWriting writing, GridEditorAxis axis, IEnumerable<string> items)
        => "<" + HolderName(writing, axis) + ">" + string.Concat(items) + "</" + HolderName(writing, axis) + ">";

    /// <summary>How the Grid's children are indented: like the first one that starts a line, else one level deeper than the Grid.</summary>
    private static string ChildIndent(GridEditorWriting writing)
    {
        var grid = writing.Source.Element;
        return grid.Children.FirstOrDefault(child => GridEditorText.StartsLine(writing.Text, child.Start)) is { } child
            ? GridEditorText.Indentation(writing.Text, child.Start)
            : GridEditorText.Indentation(writing.Text, grid.Start) + writing.Unit;
    }

    /// <summary>
    /// New <c>&lt;Grid.RowDefinitions&gt;</c> or <c>&lt;Grid.ColumnDefinitions&gt;</c> elements: rows before the existing columns element, columns after
    /// the existing rows element, else first in the Grid. As lines where the neighbour has its line to itself, else inline. A Grid written
    /// <c>&lt;Grid /&gt;</c> gets an end tag.
    /// </summary>
    private static void CreateHolders(GridEditorWriting writing, List<GridEditorAxis> created, GridEditorChange change)
    {
        var text = writing.Text;
        var grid = writing.Source.Element;
        IEnumerable<string> Items(GridEditorAxis axis) => change.Lines(axis).Select(line => NewElement(writing, axis, line));
        var atStart = new List<GridEditorAxis>();
        foreach (var axis in created)
        {
            var neighbour = writing.Source.Axis(Other(axis)).Holder;
            if (neighbour is null || created.Contains(Other(axis)))
            {
                atStart.Add(axis);
                continue;
            }
            if (axis == GridEditorAxis.Rows)
            {
                if (GridEditorText.StartsLine(text, neighbour.Start))
                {
                    var at = GridEditorText.LineStart(text, neighbour.Start);
                    writing.Region(axis, at, at, HolderLines(writing, axis, GridEditorText.Indentation(text, neighbour.Start), Items(axis)));
                }
                else writing.Region(axis, neighbour.Start, neighbour.Start, HolderInline(writing, axis, Items(axis)));
            }
            else if (GridEditorText.EndsLine(text, neighbour.End))
            {
                var at = GridEditorText.NextLineStart(text, neighbour.End);
                writing.Region(axis, at, at, HolderLines(writing, axis, GridEditorText.Indentation(text, neighbour.Start), Items(axis)));
            }
            else writing.Region(axis, neighbour.End, neighbour.End, HolderInline(writing, axis, Items(axis)));
        }
        if (atStart.Count == 0) return;
        atStart.Sort();

        if (grid.End == grid.StartTagEnd)
        {
            // <Grid ... /> has no content to go before: it becomes <Grid ...>, the definitions, and </Grid>.
            var from = grid.CloseMarkerStart;
            while (from > grid.NameEnd && char.IsWhiteSpace(text[from - 1])) from--;
            var indent = GridEditorText.Indentation(text, grid.Start);
            var body = new StringBuilder(">").Append(writing.Newline);
            foreach (var axis in atStart)
            {
                var lines = HolderLines(writing, axis, indent + writing.Unit, Items(axis));
                body.Append(lines);
                foreach (var line in GridEditorText.Lines(lines)) writing.AddDiff(axis, true, line);
            }
            body.Append(indent).Append("</").Append(grid.Name).Append('>');
            writing.Edits.Add(new(from, grid.StartTagEnd - from, body.ToString()));
            return;
        }
        if (GridEditorText.EndsLine(text, grid.StartTagEnd))
        {
            var at = GridEditorText.NextLineStart(text, grid.StartTagEnd);
            var indent = ChildIndent(writing);
            foreach (var axis in atStart) writing.Region(axis, at, at, HolderLines(writing, axis, indent, Items(axis)));
        }
        else foreach (var axis in atStart) writing.Region(axis, grid.StartTagEnd, grid.StartTagEnd, HolderInline(writing, axis, Items(axis)));
    }
}
