using System.Globalization;
using WpfStudio.Core.Text;
using WpfStudio.Core.Xaml.TemplateCopy;
using SourceAttribute = WpfStudio.Core.Wpf.XamlPropertySourceDocument.Attribute;
using SourceElement = WpfStudio.Core.Wpf.XamlPropertySourceDocument.Element;

namespace WpfStudio.Core.Xaml;

/// <summary>
/// Turns an edited list of rows and columns into the text edits of one undo step: the definitions written in the file's form, and every child's
/// <c>Grid.Row</c>, <c>Grid.Column</c> and spans renumbered so that it stays with its rows and columns. It changes no buffer.
/// </summary>
public static class GridEditorPlanner
{
    public const string StaleMessage = "The file changed since the grid was read, so nothing was written. Close this form and open it again to see the grid as it is now.";
    public const string NotWellFormedMessage = "The change would leave the XAML not well formed, so nothing was written.";
    public const string NotAsPlannedMessage = "The change could not be written as planned, so nothing was written. Edit the XAML by hand, or report this.";

    private static readonly GridEditorAxis[] Axes = [GridEditorAxis.Rows, GridEditorAxis.Columns];

    /// <summary>
    /// Plans <paramref name="change"/> on the Grid read as <paramref name="expected"/>. It refuses, with <see cref="GridEditorPlan.IsStale"/>, when the Grid
    /// no longer starts at the same place with the same text from its start tag to its end tag, so nothing is written at a stale offset.
    /// </summary>
    public static GridEditorPlan Plan(string text, GridEditorGrid expected, GridEditorChange change)
    {
        var source = GridEditorReader.ReadSource(text, expected.Start, out _);
        if (source is null || source.Grid.Source != expected.Source) return GridEditorPlan.Failed(text, StaleMessage, stale: true);
        var grid = source.Grid;
        foreach (var axis in Axes)
            if (Problem(grid.Definitions(axis), change.Lines(axis)) is { } problem) return GridEditorPlan.Failed(text, problem);

        var writing = new GridEditorWriting(source);
        GridEditorDefinitionWriter.Write(writing, change);
        var moves = new List<string>();
        var deleted = Children(writing, change, moves);
        if (Normalize(writing.Edits) is not { } edits) return GridEditorPlan.Failed(text, NotAsPlannedMessage);

        var after = WhitespaceCleanup.Apply(text, edits);
        var check = GridEditorReader.ReadSource(after, expected.Start, out _);
        if (check is null) return GridEditorPlan.Failed(text, NotWellFormedMessage);
        if (!Matches(check.Grid, change, grid.Children.Count - deleted)) return GridEditorPlan.Failed(text, NotAsPlannedMessage);
        return new(edits, after, moves, writing.Notes, writing.Diff, Deleted: deleted);
    }

    /// <summary>How many children sit in each new row and column once the change is made (deleted ones left out; a span counts in every row it covers).</summary>
    public static (int[] Rows, int[] Columns) Counts(GridEditorGrid grid, GridEditorChange change)
    {
        int[] rows = new int[change.Rows.Count], columns = new int[change.Columns.Count];
        var maps = Axes.ToDictionary(axis => axis, axis => Map(grid.Definitions(axis).Count, change.Lines(axis)));
        foreach (var child in grid.Children)
        {
            var placed = Axes.ToDictionary(axis => axis, axis => child.Placement(axis).IsKnown
                ? Place(child.Placement(axis), grid.Definitions(axis).Count, maps[axis], change.Choices(axis), OwnChoice(change, child), change.Orphans) : (Placed?)null);
            if (placed.Values.Any(place => place is { Orphaned: true, Choice: GridEditorOrphans.Delete })) continue;
            Add(placed[GridEditorAxis.Rows], rows);
            Add(placed[GridEditorAxis.Columns], columns);
        }
        return (rows, columns);

        static void Add(Placed? place, int[] counts)
        {
            if (place is not { } at) return;
            for (var i = at.Index; i < at.Index + at.Span && i < counts.Length; i++) counts[i]++;
        }
    }

    /// <summary>The children whose every row (or column) on <paramref name="axis"/> is gone from <paramref name="lines"/>: those a deletion has to ask about.</summary>
    public static IReadOnlyList<GridEditorChild> Orphans(GridEditorGrid grid, GridEditorAxis axis, IReadOnlyList<GridEditorLine> lines)
    {
        var count = grid.Definitions(axis).Count;
        var map = Map(count, lines);
        return [.. grid.Children.Where(child => child.Placement(axis).IsKnown
            && Place(child.Placement(axis), count, map, new Dictionary<int, GridEditorOrphans>(), null, GridEditorOrphans.MoveToNearest).Orphaned)];
    }

    /// <summary>Why the lines cannot be written, in words for the form; null when they can.</summary>
    private static string? Problem(GridEditorDefinitions definitions, IReadOnlyList<GridEditorLine> lines)
    {
        var axis = definitions.Axis;
        var noun = GridEditorReader.Noun(axis);
        var title = char.ToUpperInvariant(noun[0]) + noun[1..];
        var size = GridEditorReader.SizeName(axis).ToLowerInvariant();
        if (GridEditorDefinitionWriter.IsUnchanged(definitions, lines)) return null;
        if (definitions.Problem is { } problem) return $"{GridEditorReader.Plural(axis)} cannot be changed here. {problem}";
        if (lines.Count == 0) return $"A Grid has at least one {noun}. Keep one.";
        var seen = new HashSet<int>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            GridEditorDefinition? original = null;
            if (line.Original is { } index)
            {
                if (index < 0 || index >= definitions.Count || !seen.Add(index)) return $"The {noun}s no longer match the Grid. Close this form and open it again.";
                original = definitions.Items[index];
                if (original.Problem is { } locked && !GridEditorDefinitionWriter.SameValues(original, line)) return $"{title} {i}: {locked}";
            }
            if (line.Size != original?.Size && line.Size.Problem is { } sizeProblem) return $"{title} {i}: {sizeProblem}";
            double? min = null, max = null;
            if (GridEditorDefinitionWriter.Normalized(line.Min) is { } minText && minText != original?.Min)
            {
                if (!GridEditorSize.TryNumber(minText, out var value) || value < 0) return $"{title} {i}: the minimum {size} must be a number of pixels, 0 or more.";
                min = value;
            }
            if (GridEditorDefinitionWriter.Normalized(line.Max) is { } maxText && maxText != original?.Max)
            {
                if (!GridEditorSize.TryNumber(maxText, out var value) || value < 0) return $"{title} {i}: the maximum {size} must be a number of pixels, 0 or more.";
                max = value;
            }
            if ((min ?? Number(line.Min)) is { } low && (max ?? Number(line.Max)) is { } high && high < low && (min is not null || max is not null))
                return $"{title} {i}: the maximum {size} is smaller than the minimum.";
            if (GridEditorDefinitionWriter.Normalized(line.SharedSizeGroup) is { } group && group != original?.SharedSizeGroup && !IsGroupName(group))
                return $"{title} {i}: a shared size group is a name of letters, digits and underscores that does not start with a digit.";
        }
        return null;
    }

    private static double? Number(string? text) => text is not null && GridEditorSize.TryNumber(text, out var value) ? value : null;

    /// <summary>What WPF accepts as a SharedSizeGroup: a letter or underscore, then letters, digits and underscores.</summary>
    public static bool IsGroupName(string group) => group.Length > 0 && (char.IsLetter(group[0]) || group[0] == '_') && group.All(c => char.IsLetterOrDigit(c) || c == '_');

    /// <summary>For each original definition, its index in the new list, or null when it is deleted.</summary>
    private static int?[] Map(int count, IReadOnlyList<GridEditorLine> lines)
    {
        var map = new int?[count];
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].Original is { } original && original >= 0 && original < count) map[original] = i;
        return map;
    }

    private static bool IsIdentity(int?[] map, int newCount)
    {
        if (map.Length != newCount) return false;
        for (var i = 0; i < map.Length; i++)
            if (map[i] != i) return false;
        return true;
    }

    /// <summary>Where a child goes: its first and last kept rows, new rows between them included. <paramref name="Target"/> is the original row an orphan moves to.</summary>
    private readonly record struct Placed(int Index, int Span, bool Orphaned, GridEditorOrphans Choice = GridEditorOrphans.MoveToNearest, int Target = 0);

    /// <summary>The choice made for this child, or null to go by its first row's.</summary>
    private static GridEditorOrphans? OwnChoice(GridEditorChange change, GridEditorChild child)
        => change.ChildOrphans.TryGetValue(child.Start, out var own) ? own : null;

    private static Placed Place(GridEditorPlacement placement, int count, int?[] map, IReadOnlyDictionary<int, GridEditorOrphans> choices, GridEditorOrphans? own,
        GridEditorOrphans fallback)
    {
        var (index, span) = placement.Effective(count);
        int? first = null, last = null;
        for (var k = index; k < index + span; k++)
            if (map[k] is { } at)
            {
                first = Math.Min(first ?? at, at);
                last = Math.Max(last ?? at, at);
            }
        if (first is { } start) return new(start, last!.Value - start + 1, false);
        var choice = own ?? (choices.TryGetValue(index, out var chosen) ? chosen : fallback);
        // Nearest kept row: above first, as the question offers, else below.
        for (var k = index - 1; k >= 0; k--)
            if (map[k] is { } above) return new(above, 1, true, choice, k);
        for (var k = index + span; k < count; k++)
            if (map[k] is { } below) return new(below, 1, true, choice, k);
        return new(0, 1, true, choice, -1);
    }

    /// <summary>Renumbers or deletes the children, reporting each one that moves. Returns how many were deleted.</summary>
    private static int Children(GridEditorWriting writing, GridEditorChange change, List<string> moves)
    {
        var grid = writing.Source.Grid;
        var text = writing.Text;
        var maps = Axes.ToDictionary(axis => axis, axis => Map(grid.Definitions(axis).Count, change.Lines(axis)));
        var unchanged = Axes.ToDictionary(axis => axis, axis => IsIdentity(maps[axis], change.Lines(axis).Count));
        var deleted = 0;
        for (var c = 0; c < grid.Children.Count; c++)
        {
            var child = grid.Children[c];
            var element = writing.Source.Children[c];
            var placed = new Dictionary<GridEditorAxis, Placed>();
            string? deletion = null;
            foreach (var axis in Axes)
            {
                if (unchanged[axis]) continue;
                var placement = child.Placement(axis);
                if (!placement.IsKnown)
                {
                    writing.Notes.Add($"{child.Label}: {placement.Problem}, so it was left where it is.");
                    continue;
                }
                var place = Place(placement, grid.Definitions(axis).Count, maps[axis], change.Choices(axis), OwnChoice(change, child), change.Orphans);
                if (place is { Orphaned: true, Choice: GridEditorOrphans.Delete }) deletion ??= "is deleted with " + Rows(axis, placement.Effective(grid.Definitions(axis).Count));
                placed[axis] = place;
            }
            if (deletion is not null)
            {
                writing.Edits.Add(Removal(text, element));
                moves.Add($"{child.Label} {deletion}");
                deleted++;
                continue;
            }

            var changes = new List<(string, SourceAttribute?, string?)>();
            var parts = new List<string>();
            foreach (var (axis, place) in placed)
            {
                var placement = child.Placement(axis);
                var (index, span) = placement.Effective(grid.Definitions(axis).Count);
                var newCount = change.Lines(axis).Count;
                var member = axis == GridEditorAxis.Rows ? "Grid.Row" : "Grid.Column";
                var noun = GridEditorReader.Noun(axis);
                // A written value is changed, never removed; one that was not written is added only when it is not the default. A child that stays
                // where it is keeps a value WPF clamps (Grid.Row="5" of three rows) unless the new rows would let it land elsewhere.
                var indexAfter = Math.Min(placement.Index, newCount - 1);
                if (place.Index != index ? place.Index != placement.Index : place.Index != indexAfter)
                {
                    changes.Add((AttachedName(writing, element, member), GridEditorReader.AttachedAttribute(element, member), place.Index.ToString(CultureInfo.InvariantCulture)));
                    indexAfter = place.Index;
                }
                if (place.Span != Math.Clamp(placement.Span, 1, Math.Max(1, newCount - indexAfter)))
                    changes.Add((AttachedName(writing, element, member + "Span"), GridEditorReader.AttachedAttribute(element, member + "Span"), place.Span.ToString(CultureInfo.InvariantCulture)));

                if (place.Orphaned)
                    parts.Add($"moves from {Rows(axis, (index, span))}, which {(span == 1 ? "is" : "are")} deleted, to "
                        + (place.Target < 0 ? $"{noun} {place.Index}" : place.Target == place.Index ? $"{noun} {place.Index}" : $"{noun} {place.Target} (now {noun} {place.Index})"));
                else
                {
                    if (place.Index != index) parts.Add($"moves from {noun} {index} to {noun} {place.Index}");
                    if (place.Span != span) parts.Add($"spans {place.Span} {noun}{(place.Span == 1 ? "" : "s")} instead of {span}");
                }
            }
            if (changes.Count > 0) writing.Edits.AddRange(GridEditorAttributes.Edits(text, element, changes, GridEditorAttributes.PreferredQuote(element)));
            if (parts.Count > 0) moves.Add($"{child.Label} {string.Join(", ", parts)}");
        }
        return deleted;
    }

    private static string Rows(GridEditorAxis axis, (int Index, int Span) range)
        => range.Span == 1 ? $"{GridEditorReader.Noun(axis)} {range.Index}" : $"{GridEditorReader.Noun(axis)}s {range.Index} to {range.Index + range.Span - 1}";

    /// <summary>How an attached property of the Grid is spelled on <paramref name="element"/>: unprefixed where WPF's namespace is the default, else with its prefix.</summary>
    private static string AttachedName(GridEditorWriting writing, SourceElement element, string member)
    {
        var xml = element.Xml;
        if (TemplateCopyTarget.IsPresentationNamespace(xml.GetDefaultNamespace().NamespaceName)) return member;
        var prefix = xml.GetPrefixOfNamespace(writing.Source.Element.Xml.Name.Namespace);
        return prefix is not null ? prefix + ":" + member : writing.Prefix + member;
    }

    /// <summary>A child deleted with its row: its whole lines when it has them to itself, else the element and the spaces before it.</summary>
    private static TextReplacement Removal(string text, SourceElement element)
    {
        var lineStart = GridEditorText.LineStart(text, element.Start);
        if (GridEditorText.IsBlank(text, lineStart, element.Start) && GridEditorText.EndsLine(text, element.End))
            return new(lineStart, GridEditorText.NextLineStart(text, element.End) - lineStart, "");
        var from = element.Start;
        while (from > lineStart && text[from - 1] is ' ' or '\t') from--;
        return new(from, element.End - from, "");
    }

    /// <summary>
    /// The edits in order, an insertion merged into an edit that starts where it does (so that both the editor, which applies them from the end, and
    /// <see cref="WhitespaceCleanup.Apply"/> read them the same), or null when two of them overlap.
    /// </summary>
    private static List<TextReplacement>? Normalize(List<TextReplacement> edits)
    {
        var result = new List<TextReplacement>();
        foreach (var edit in edits.Select((edit, order) => (edit, order)).OrderBy(item => item.edit.Start).ThenBy(item => item.edit.Length == 0 ? 0 : 1).ThenBy(item => item.order).Select(item => item.edit))
        {
            if (edit.Length == 0 && edit.Text.Length == 0) continue;
            if (result.Count > 0 && result[^1] is { Length: 0 } insertion && insertion.Start == edit.Start)
            {
                result[^1] = new(edit.Start, edit.Length, insertion.Text + edit.Text);
                continue;
            }
            if (result.Count > 0 && edit.Start < result[^1].Start + result[^1].Length) return null;
            result.Add(edit);
        }
        return result;
    }

    /// <summary>The Grid read back from the result has the planned rows, columns and children: a guard against writing something else.</summary>
    private static bool Matches(GridEditorGrid after, GridEditorChange change, int children)
    {
        foreach (var axis in Axes)
        {
            var items = after.Definitions(axis).Items;
            var lines = change.Lines(axis);
            if (items.Count != lines.Count) return false;
            for (var i = 0; i < lines.Count; i++)
                if (!GridEditorDefinitionWriter.SameValues(items[i], lines[i] with { Original = i })) return false;
        }
        return after.Children.Count == children;
    }
}
