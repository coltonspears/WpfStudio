using System.Globalization;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Xaml;

/// <summary>Which definitions of a Grid: its rows or its columns.</summary>
public enum GridEditorAxis { Rows, Columns }

/// <summary>
/// How a Grid writes one kind of definition: not at all (WPF then makes one row or column that fills it), as
/// <c>&lt;Grid.RowDefinitions&gt;</c> elements, or as the short attribute <c>RowDefinitions="Auto,*"</c> of .NET 9 and later.
/// </summary>
public enum GridEditorForm { None, Elements, Attribute }

/// <summary>A row height or column width: Auto, a star weight, pixels, or a value kept as written (markup, or a unit such as 1in).</summary>
public enum GridEditorSizeKind { Auto, Star, Pixel, AsWritten }

/// <summary>What happens to a child whose every row (or column) is deleted: it moves to the nearest row that is kept, or it is deleted with it.</summary>
public enum GridEditorOrphans { MoveToNearest, Delete }

/// <summary>
/// The size of one row or column. Two sizes that mean the same are equal (<c>1*</c> and <c>*</c>, <c>100</c> and <c>100px</c>), so a
/// definition whose size is unchanged keeps the text it was written with.
/// </summary>
public sealed record GridEditorSize(GridEditorSizeKind Kind, double Value, string? Written = null)
{
    public static GridEditorSize Auto { get; } = new(GridEditorSizeKind.Auto, 0);
    /// <summary><c>*</c>, the default: a definition with it writes no Height or Width at all.</summary>
    public static GridEditorSize OneStar { get; } = new(GridEditorSizeKind.Star, 1);
    public static GridEditorSize Stars(double weight) => new(GridEditorSizeKind.Star, weight);
    public static GridEditorSize Pixels(double pixels) => new(GridEditorSizeKind.Pixel, pixels);
    public static GridEditorSize AsWritten(string text) => new(GridEditorSizeKind.AsWritten, 0, text);

    public bool IsDefault => Kind == GridEditorSizeKind.Star && Value == 1;

    /// <summary>Reads a GridLength as WPF does; null or empty is the default <c>*</c>, and anything it cannot hold as a number is kept as written.</summary>
    public static GridEditorSize Parse(string? text)
    {
        if (text is null) return OneStar;
        var value = text.Trim();
        if (value.Length == 0) return OneStar;
        if (value.Equals("Auto", StringComparison.OrdinalIgnoreCase)) return Auto;
        if (value.EndsWith('*'))
        {
            var weight = value[..^1].Trim();
            if (weight.Length == 0) return OneStar;
            return TryNumber(weight, out var stars) && stars > 0 ? Stars(stars) : AsWritten(text);
        }
        if (value.EndsWith("px", StringComparison.OrdinalIgnoreCase)) value = value[..^2].Trim();
        return TryNumber(value, out var pixels) && pixels >= 0 ? Pixels(pixels) : AsWritten(text);
    }

    /// <summary>The shortest text for this size: <c>Auto</c>, <c>*</c>, <c>2*</c>, <c>120</c>; a size kept as written is its text.</summary>
    public string Format() => Kind switch
    {
        GridEditorSizeKind.Auto => "Auto",
        GridEditorSizeKind.Star => Value == 1 ? "*" : Number(Value) + "*",
        GridEditorSizeKind.Pixel => Number(Value),
        _ => Written ?? "",
    };

    /// <summary>Why this size cannot be written, in words for the form; null when it can.</summary>
    public string? Problem => Kind switch
    {
        GridEditorSizeKind.Star when !(double.IsFinite(Value) && Value > 0) => "A star weight must be more than 0.",
        GridEditorSizeKind.Pixel when !(double.IsFinite(Value) && Value >= 0) => "A size in pixels must be 0 or more.",
        GridEditorSizeKind.AsWritten when string.IsNullOrWhiteSpace(Written) => "Choose Auto, Star or Pixels.",
        _ => null,
    };

    /// <summary>A number as XAML writes it: invariant, at most four decimals, no trailing zeros.</summary>
    public static string Number(double value) => Math.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture);

    internal static bool TryNumber(string text, out double value)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}

/// <summary>
/// One row or column as the file declares it. <paramref name="Min"/>, <paramref name="Max"/> and <paramref name="SharedSizeGroup"/> are the
/// decoded attribute values, null when not set; a markup value such as <c>{StaticResource RowHeight}</c> is kept as written.
/// <paramref name="IsImplicit"/> marks the one row or column WPF makes when the Grid declares none. <paramref name="Problem"/> says why the
/// form can move or delete it but not change it (its size is set with element syntax).
/// </summary>
public sealed record GridEditorDefinition(int Index, GridEditorSize Size, string? Min = null, string? Max = null, string? SharedSizeGroup = null,
    string? Name = null, bool IsImplicit = false, string? Problem = null);

/// <summary>A Grid's rows or columns: how they are written and each one in order (at least one). <paramref name="Problem"/> says why they cannot be edited here.</summary>
public sealed record GridEditorDefinitions(GridEditorAxis Axis, GridEditorForm Form, IReadOnlyList<GridEditorDefinition> Items, string? Problem = null)
{
    public bool CanEdit => Problem is null;
    public int Count => Items.Count;
}

/// <summary>
/// A child's <c>Grid.Row</c> and <c>Grid.RowSpan</c> (or the column pair) as written; 0 and 1 when not written. <paramref name="Problem"/> says why it is
/// left alone (a binding, or text that is not a whole number).
/// </summary>
public sealed record GridEditorPlacement(int Index, int Span, bool IndexWritten, bool SpanWritten, string? Problem = null)
{
    public static GridEditorPlacement Default { get; } = new(0, 1, false, false);
    public bool IsKnown => Problem is null;

    /// <summary>The first row and the number of rows covered in a grid of <paramref name="count"/> rows, clamped as WPF clamps them.</summary>
    public (int Index, int Span) Effective(int count)
    {
        var index = Math.Clamp(Index, 0, Math.Max(0, count - 1));
        return (index, Math.Clamp(Span, 1, Math.Max(1, count - index)));
    }
}

/// <summary>A direct child of the Grid: where it starts, how a report names it (<c>Button "Save"</c>), and its row and column.</summary>
public sealed record GridEditorChild(int Start, int End, string Name, string Label, int Line, GridEditorPlacement Row, GridEditorPlacement Column)
{
    public GridEditorPlacement Placement(GridEditorAxis axis) => axis == GridEditorAxis.Rows ? Row : Column;
}

/// <summary>
/// A Grid as the editor reads it. <see cref="Source"/> is the element's exact text from its start tag to its end tag, which Apply compares with the
/// document so that nothing is written at a stale offset. <see cref="CaretRow"/> and <see cref="CaretColumn"/> are the row and column of the element
/// at the caret, or of the definition it is in.
/// </summary>
public sealed record GridEditorGrid(int Start, int End, string Name, string? XName, int Line, string StartTag, string Source,
    GridEditorDefinitions Rows, GridEditorDefinitions Columns, IReadOnlyList<GridEditorChild> Children, IReadOnlyList<string> SharedSizeGroups,
    int? CaretRow = null, int? CaretColumn = null)
{
    /// <summary>"Grid · LayoutRoot", or "Grid on line 12" when it has no name.</summary>
    public string Title => XName is { Length: > 0 } name ? $"{Name} · {name}" : $"{Name} on line {Line}";
    public GridEditorDefinitions Definitions(GridEditorAxis axis) => axis == GridEditorAxis.Rows ? Rows : Columns;
    public int? Caret(GridEditorAxis axis) => axis == GridEditorAxis.Rows ? CaretRow : CaretColumn;
}

/// <summary>The Grid read, or why there is none.</summary>
public sealed record GridEditorRead(GridEditorGrid? Grid, string? Error);

/// <summary>
/// One row or column of the edited list: <paramref name="Original"/> is the index of the definition it was read as (null for a new one). Values are
/// decoded text; null or empty leaves the attribute out. An unchanged value keeps the text the file had.
/// </summary>
public sealed record GridEditorLine(int? Original, GridEditorSize Size, string? Min = null, string? Max = null, string? SharedSizeGroup = null)
{
    public static GridEditorLine From(GridEditorDefinition definition)
        => new(definition.Index, definition.Size, definition.Min, definition.Max, definition.SharedSizeGroup);
}

/// <summary>
/// The rows and columns the Grid should have, in order. A child whose rows are all deleted follows the choice made for it in
/// <see cref="ChildOrphans"/> (by <see cref="GridEditorChild.Start"/>), else the one made for its first row in <see cref="RowOrphans"/> (by original
/// index), else <paramref name="Orphans"/>; columns likewise.
/// </summary>
public sealed record GridEditorChange(IReadOnlyList<GridEditorLine> Rows, IReadOnlyList<GridEditorLine> Columns, GridEditorOrphans Orphans = GridEditorOrphans.MoveToNearest)
{
    public IReadOnlyDictionary<int, GridEditorOrphans> RowOrphans { get; init; } = new Dictionary<int, GridEditorOrphans>();
    public IReadOnlyDictionary<int, GridEditorOrphans> ColumnOrphans { get; init; } = new Dictionary<int, GridEditorOrphans>();
    /// <summary>The choice made for one child when the row (or column) deleted last took its final one; it wins over the others.</summary>
    public IReadOnlyDictionary<int, GridEditorOrphans> ChildOrphans { get; init; } = new Dictionary<int, GridEditorOrphans>();

    public IReadOnlyList<GridEditorLine> Lines(GridEditorAxis axis) => axis == GridEditorAxis.Rows ? Rows : Columns;
    public IReadOnlyDictionary<int, GridEditorOrphans> Choices(GridEditorAxis axis) => axis == GridEditorAxis.Rows ? RowOrphans : ColumnOrphans;

    /// <summary>The Grid as it is: planning it changes nothing.</summary>
    public static GridEditorChange Unchanged(GridEditorGrid grid)
        => new([.. grid.Rows.Items.Select(GridEditorLine.From)], [.. grid.Columns.Items.Select(GridEditorLine.From)]);
}

/// <summary>A line of the definitions' diff: the text of a line taken away or added, without its indentation.</summary>
public sealed record GridEditorDiffLine(GridEditorAxis Axis, bool IsAdded, string Text)
{
    public string Marker => IsAdded ? "+" : "−";
}

/// <summary>
/// The text edits of one change, to apply as one undo step, relative to the text the plan was made from and in order, none overlapping; the text
/// they make; what moves, in words (<see cref="Deleted"/> of them are children deleted with their row); notes (children left alone, a form that
/// had to change); and the definitions' diff. With <see cref="Error"/> nothing may be written; <see cref="IsStale"/> says the document changed
/// since the Grid was read.
/// </summary>
public sealed record GridEditorPlan(IReadOnlyList<TextReplacement> Edits, string Text, IReadOnlyList<string> Moves, IReadOnlyList<string> Notes,
    IReadOnlyList<GridEditorDiffLine> Diff, string? Error = null, bool IsStale = false, int Deleted = 0)
{
    public bool HasChanges => Edits.Count > 0;
    internal static GridEditorPlan Failed(string text, string error, bool stale = false) => new([], text, [], [], [], error, stale);
}

/// <summary>The XAML Ctrl+. offers that open the grid editor with a row already inserted next to the caret's row.</summary>
public static class GridEditorKinds
{
    public const string InsertRowAbove = "GridEditor.InsertRowAbove", InsertRowBelow = "GridEditor.InsertRowBelow";
    public const string InsertRowAboveTitle = "Insert row above…", InsertRowBelowTitle = "Insert row below…";

    /// <summary>True for one of these kinds; <paramref name="below"/> says which.</summary>
    public static bool TryParse(string? kind, out bool below)
    {
        below = kind == InsertRowBelow;
        return kind is InsertRowAbove or InsertRowBelow;
    }
}
