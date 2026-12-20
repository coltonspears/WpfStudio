using System.Globalization;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.Xaml.XamlInspections;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// Understands a Grid's rows and columns as its markup declares them: reports cells outside them, and inserts or removes a row
/// or column while keeping every element where it was. Anything not written as a plain number or definition is left alone.
/// </summary>
internal static class XamlGrid
{
    /// <summary>The names of one direction. Everything below is the same for rows and for columns.</summary>
    private sealed record Axis(string Noun, string Size, string Before, string After)
    {
        public string Index => "Grid." + Noun;
        public string Span => "Grid." + Noun + "Span";
        public string Definition => Noun + "Definition";
        public string Definitions => Noun + "Definitions";
        public string Word => Noun.ToLowerInvariant();
        public string Count(int count) => count == 1 ? "1 " + Word : $"{count} {Word}s";
    }

    private static readonly Axis Rows = new("Row", "Height", "above", "below"), Columns = new("Column", "Width", "to the left", "to the right");

    /// <summary>
    /// The definitions of one direction, as source spans. They are written as child elements of <paramref name="Holder"/>, or
    /// since .NET 10 as a list of sizes in <paramref name="Shorthand"/>. Neither means the Grid has its one implicit row or column.
    /// </summary>
    private sealed record Track(Axis Axis, IReadOnlyList<(int Start, int End)> Definitions, Element? Holder, XamlSyntax.Attribute? Shorthand);

    /// <summary>An element in the Grid and where it is put. <paramref name="IsLiteral"/> is false when a binding or resource decides that.</summary>
    private sealed record Cell(Element Element, XamlSyntax.Attribute? Index, int At, XamlSyntax.Attribute? Span, int Length, bool IsLiteral);

    // ------------------------------------------------------------------ Inspections

    public static IEnumerable<Finding> Inspect(IReadOnlyList<Element> elements, CancellationToken token)
    {
        foreach (var grid in elements.Where(IsGrid))
        foreach (var axis in new[] { Rows, Columns })
        {
            token.ThrowIfCancellationRequested();
            if (XamlSchemaService.IgnoredElement(grid) || ReadTrack(grid, axis) is not { } track) continue;
            int count = track.Definitions.Count;
            // Code behind a named Grid may add its rows; nothing in the markup says so.
            bool mayGrow = count == 0 && grid.Attributes.Any(attribute => attribute.Name is "Name" || SplitName(attribute.Name).Local == "Name");
            foreach (var cell in Cells(grid, axis).Where(cell => cell.IsLiteral))
            {
                if (cell.Index is { } index && cell.At < 0)
                    yield return new("XAMLGRID003", $"{axis.Index} cannot be negative.", index.ValueStart, index.ValueEnd - index.ValueStart, "Error");
                else if (cell.Index is { } outside && cell.At >= Math.Max(1, count) && !mayGrow)
                    yield return new("XAMLGRID001", count == 0
                        ? $"{axis.Index} {cell.At} has no effect: this Grid defines no {axis.Word}s, so everything is in {axis.Word} 0."
                        : $"{axis.Index} {cell.At} is outside this Grid, which has {axis.Count(count)}. The element lands in {axis.Word} {count - 1}.",
                        outside.ValueStart, outside.ValueEnd - outside.ValueStart, "Warning");
                if (cell.Span is not { } span) continue;
                if (cell.Length < 1)
                    yield return new("XAMLGRID003", $"{axis.Span} must be at least 1.", span.ValueStart, span.ValueEnd - span.ValueStart, "Error");
                else if (cell.At >= 0 && cell.At < Math.Max(1, count) && cell.At + cell.Length > Math.Max(1, count) && !mayGrow)
                    yield return new("XAMLGRID002", $"{axis.Span} {cell.Length} reaches past the last {axis.Word}; this Grid has {axis.Count(Math.Max(1, count))}.",
                        span.ValueStart, span.ValueEnd - span.ValueStart, "Info");
            }
        }
    }

    // ------------------------------------------------------------------ Actions

    public static IEnumerable<XamlCodeAction> GetCodeActions(IReadOnlyList<Element> elements, string path, string text, int position, long version, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // The caret in a line's indentation means the element that line starts with.
        if (position < text.Length && IndentBefore(text, position) is not null) while (position < text.Length && text[position] is ' ' or '\t') position++;
        if (elements.LastOrDefault(element => position >= element.Start && position <= element.StartTagEnd) is not { } element || XamlSchemaService.IgnoredElement(element)) yield break;
        XamlCodeAction Create(string title, IEnumerable<TextEdit> edits) => Action(title, path, text, version, edits);

        // On the Grid itself: its sizes when the caret is in a list of them, otherwise a new last row or column.
        if (IsGrid(element))
        {
            var listed = new[] { Rows, Columns }.FirstOrDefault(axis => element.Attribute(axis.Definitions) is { } sizes && position >= sizes.NameStart && position <= sizes.ValueEnd + 1);
            foreach (var axis in listed is not null ? [listed] : new[] { Rows, Columns })
            {
                if (!element.IsClosed || ReadTrack(element, axis) is not { } track) continue;
                if (listed is not null && track.Definitions.Count > 0)
                {
                    int at = track.Definitions.TakeWhile(definition => definition.End < position).Count();
                    foreach (var action in Around(element, track, Math.Min(at, track.Definitions.Count - 1))) yield return action;
                }
                else if (position <= element.NameStart + element.NameLength && element.EndTagStart is not null)
                    yield return Create(track.Definitions.Count == 0 ? $"Define {axis.Word}s" : $"Add {axis.Word}", Append(element, track, track.Definitions.Count == 0 ? 2 : 1));
            }
            // A Grid is often a cell of another one, so what applies to cells follows.
        }

        // On a definition, or on the element that holds them.
        foreach (var axis in new[] { Rows, Columns })
        {
            bool holds = element.LocalName == "Grid." + axis.Definitions, defines = element.LocalName == axis.Definition && element.Parent?.LocalName == "Grid." + axis.Definitions;
            if (!holds && !defines) continue;
            if ((holds ? element.Parent : element.Parent!.Parent) is not { IsClosed: true } grid || !IsGrid(grid) || ReadTrack(grid, axis) is not { } track) yield break;
            if (holds)
            {
                yield return Create($"Add {axis.Word}", Append(grid, track, 1));
                yield break;
            }
            int at = track.Definitions.ToList().FindIndex(definition => definition.Start == element.Start);
            if (at >= 0) foreach (var action in Around(grid, track, at)) yield return action;
            yield break;
        }

        // On Grid.Row, Grid.Column or a span of an element in a Grid.
        if (element.Parent is not { } parent || (parent.LocalName == "Grid.Children" ? parent.Parent : parent) is not { IsClosed: true } owner || !IsGrid(owner)) yield break;
        foreach (var axis in new[] { Rows, Columns })
        {
            if (!element.Attributes.Any(attribute => (IsAttached(attribute, axis.Index) || IsAttached(attribute, axis.Span)) && position >= attribute.NameStart && position <= attribute.ValueEnd + 1)) continue;
            if (ReadTrack(owner, axis) is not { } track || ReadCell(element, axis) is not { IsLiteral: true, At: >= 0 } cell) yield break;
            int count = track.Definitions.Count;
            if (cell.At < count)
            {
                foreach (var action in Around(owner, track, cell.At)) yield return action;
                yield break;
            }
            if (cell.At == 0 || cell.Index is null) yield break;
            // Far outside is more likely a slip of the keyboard than a wish for a hundred rows.
            if (cell.At - count < 20)
                yield return Create(count == 0 ? $"Define {axis.Count(cell.At + 1)}" : $"Add {axis.Count(cell.At + 1 - count)} so that {axis.Word} {cell.At} exists", Append(owner, track, cell.At + 1 - count));
            yield return Create($"Change {axis.Index} to {Math.Max(0, count - 1)}", [Replace(cell.Index, Math.Max(0, count - 1))]);
            yield break;
        }

        IEnumerable<XamlCodeAction> Around(Element grid, Track track, int at)
        {
            var cells = Cells(grid, track.Axis);
            // A cell whose place is bound cannot be moved along, and would end up beside where it belongs.
            if (cells.Any(cell => !cell.IsLiteral)) yield break;
            yield return Create($"Insert {track.Axis.Word} {track.Axis.Before}", Insert(grid, track, cells, at));
            yield return Create($"Insert {track.Axis.Word} {track.Axis.After}", Insert(grid, track, cells, at + 1));
            yield return Create($"Remove {track.Axis.Word} {at}", Remove(track, cells, at));
        }

        // ------------------------------------------------------------------ Edits

        // New rows are Auto: an empty one takes no space, so nothing on screen moves until something is put in it.
        string Definition(Element grid, Axis axis, bool sized = true) => $"<{Prefix(grid)}{axis.Definition}{(sized ? $" {axis.Size}=\"Auto\"" : "")} />";

        IEnumerable<TextEdit> Append(Element grid, Track track, int added)
        {
            var axis = track.Axis;
            if (track.Definitions.Count > 0)
            {
                for (int i = 0; i < added; i++) yield return InsertDefinition(grid, track, track.Definitions.Count);
                yield break;
            }
            // The last one takes what is left, as the Grid's implicit row did.
            var newLine = NewLine(text);
            var gridIndent = IndentBefore(text, grid.Start) ?? "";
            var childIndent = grid.Children.Select(child => IndentBefore(text, child.Start)).FirstOrDefault(indent => indent is not null) ?? gridIndent + "    ";
            var unit = childIndent.Length > gridIndent.Length && childIndent.StartsWith(gridIndent, StringComparison.Ordinal) ? childIndent[gridIndent.Length..] : "    ";
            var name = $"{Prefix(grid)}Grid.{axis.Definitions}";
            var block = string.Concat($"<{name}>", string.Concat(Enumerable.Range(0, added).Select(i => newLine + childIndent + unit + Definition(grid, axis, sized: i < added - 1))), newLine, childIndent, $"</{name}>");
            if (track.Shorthand is { } empty) yield return Removal(text, empty);
            if (track.Holder is { } holder) yield return new(holder.Start, holder.End - holder.Start, block);
            else yield return new(grid.StartTagEnd, 0, newLine + childIndent + block);
        }

        TextEdit InsertDefinition(Element grid, Track track, int at)
        {
            bool last = at == track.Definitions.Count;
            if (track.Shorthand is { } sizes)
            {
                var separator = sizes.Value.Text.Contains(", ", StringComparison.Ordinal) ? ", " : sizes.Value.Text.Contains(',') ? "," : track.Definitions.Count > 1 ? " " : ",";
                return last ? new(track.Definitions[^1].End, 0, separator + "Auto") : new(track.Definitions[at].Start, 0, "Auto" + separator);
            }
            var neighbour = last ? track.Definitions[^1] : track.Definitions[at];
            var between = IndentBefore(text, neighbour.Start) is { } indent ? NewLine(text) + indent : "";
            return last ? new(neighbour.End, 0, between + Definition(grid, track.Axis)) : new(neighbour.Start, 0, Definition(grid, track.Axis) + between);
        }

        IEnumerable<TextEdit> Insert(Element grid, Track track, IReadOnlyList<Cell> cells, int at)
        {
            yield return InsertDefinition(grid, track, at);
            foreach (var cell in cells)
                if (cell.At >= at) yield return SetIndex(grid, track.Axis, cell, cell.At + 1);
                // An element that covers both sides of the new row goes on covering them.
                else if (cell.Span is { } span && cell.At + cell.Length > at) yield return Replace(span, cell.Length + 1);
        }

        IEnumerable<TextEdit> Remove(Track track, IReadOnlyList<Cell> cells, int at)
        {
            if (track.Shorthand is { } sizes)
                yield return track.Definitions.Count == 1 ? Removal(text, sizes)
                    : at + 1 < track.Definitions.Count ? new(track.Definitions[at].Start, track.Definitions[at + 1].Start - track.Definitions[at].Start, "")
                    : new(track.Definitions[at - 1].End, track.Definitions[at].End - track.Definitions[at - 1].End, "");
            else if (track.Definitions.Count == 1 && track.Holder is { EndTagStart: { } closing } holder
                && string.IsNullOrWhiteSpace(string.Concat(text.AsSpan(holder.StartTagEnd, track.Definitions[0].Start - holder.StartTagEnd), text.AsSpan(track.Definitions[0].End, closing - track.Definitions[0].End))))
                yield return Removal(text, holder.Start, holder.End);
            else yield return Removal(text, track.Definitions[at].Start, track.Definitions[at].End);
            int last = Math.Max(0, track.Definitions.Count - 2);
            foreach (var cell in cells)
            {
                // Elements in the removed row stay in the Grid, in the row that takes its place.
                if (cell.Index is { } index && (cell.At > at || cell.At == at && at > last)) yield return Replace(index, Math.Max(0, cell.At - 1));
                if (cell.Span is { } span && cell.Length > 1 && cell.At <= at && at < cell.At + cell.Length)
                    yield return cell.Length == 2 ? Removal(text, span) : Replace(span, cell.Length - 1);
            }
        }
    }

    private static TextEdit Replace(XamlSyntax.Attribute attribute, int value) =>
        new(attribute.ValueStart, attribute.ValueEnd - attribute.ValueStart, value.ToString(CultureInfo.InvariantCulture));

    private static TextEdit SetIndex(Element grid, Axis axis, Cell cell, int value) => cell.Index is { } index ? Replace(index, value)
        : new(cell.Element.NameStart + cell.Element.NameLength, 0, $" {Prefix(grid)}{axis.Index}=\"{value.ToString(CultureInfo.InvariantCulture)}\"");

    private static string Prefix(Element grid) => SplitName(grid.Name).Prefix is { Length: > 0 } prefix ? prefix + ":" : "";

    // ------------------------------------------------------------------ Reading

    private static bool IsGrid(Element element) => element.LocalName == "Grid" && element.Namespace == Presentation;

    private static Track? ReadTrack(Element grid, Axis axis)
    {
        var holders = grid.Children.Where(child => child.LocalName == "Grid." + axis.Definitions && child.Namespace == Presentation).ToArray();
        var shorthand = grid.Attribute(axis.Definitions);
        if (holders.Length > 1 || holders.Length == 1 && shorthand is not null) return null;
        if (shorthand is not null) return Sizes(shorthand) is { } sizes ? new(axis, sizes, null, shorthand) : null;
        if (holders.Length == 0) return new(axis, [], null, null);
        // A collection element, a resource or a vendor's own definition may stand for any number of rows.
        return holders[0].Children.All(child => child.LocalName == axis.Definition && child.Namespace == Presentation && child.IsClosed)
            ? new(axis, holders[0].Children.Select(child => (child.Start, child.End)).ToArray(), holders[0], null) : null;
    }

    private static IReadOnlyList<(int Start, int End)>? Sizes(XamlSyntax.Attribute shorthand)
    {
        var text = shorthand.Value.Text;
        // Entities would make offsets in the value differ from offsets in the file; sizes have no use for them.
        if (text.TrimStart().StartsWith('{') || text.Length != shorthand.ValueEnd - shorthand.ValueStart) return null;
        var sizes = new List<(int, int)>();
        for (int i = 0; i < text.Length;)
        {
            if (char.IsWhiteSpace(text[i]) || text[i] == ',')
            {
                i++;
                continue;
            }
            int start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != ',') i++;
            sizes.Add((shorthand.ValueStart + start, shorthand.ValueStart + i));
        }
        return sizes;
    }

    private static IReadOnlyList<Cell> Cells(Element grid, Axis axis) => grid.Children
        .SelectMany(child => child.LocalName == "Grid.Children" ? child.Children : [child])
        .Where(child => !child.LocalName.Contains('.') && !XamlSchemaService.IgnoredElement(child))
        .Select(child => ReadCell(child, axis)).ToArray();

    private static Cell ReadCell(Element element, Axis axis)
    {
        var index = element.Attributes.FirstOrDefault(attribute => IsAttached(attribute, axis.Index));
        var span = element.Attributes.FirstOrDefault(attribute => IsAttached(attribute, axis.Span));
        int at = 0, length = 1;
        bool literal = (index is null || int.TryParse(index.Value.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out at))
            && (span is null || int.TryParse(span.Value.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out length))
            && !element.Children.Any(child => child.LocalName == axis.Index || child.LocalName == axis.Span);
        return new(element, index, at, span, length, literal);
    }

    private static bool IsAttached(XamlSyntax.Attribute attribute, string name)
    {
        var (prefix, local) = SplitName(attribute.Name);
        return local == name && (prefix.Length == 0 || attribute.Owner.LookupNamespace(prefix) == Presentation);
    }
}
