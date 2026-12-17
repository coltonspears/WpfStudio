using System.Globalization;

namespace WpfStudio.Core.Debugging.DebugVisualiser;

/// <summary>
/// One cell. <paramref name="Text"/> is the whole value, a string unescaped, for copying and sorting;
/// <paramref name="Display"/> is one line of it for the grid. <paramref name="Value"/> is what the cell came from,
/// so a string can be opened whole; null for the index column and an item without that member.
/// </summary>
public sealed record DebugVisualiserCell(string Text, string Display, DebugVisualiserValue? Value)
{
    public static DebugVisualiserCell Empty { get; } = new("", "", null);
    /// <summary>A string, which the text visualiser can open.</summary>
    public bool IsString => Value is { } value && DebugVisualiserClassifier.IsStringType(value.Type) && DebugVisualiserLiteral.Parse(value.Value) is not null;
}

/// <summary>One item as a row of cells, in the order of the table's columns.</summary>
public sealed record DebugVisualiserRow(int Index, IReadOnlyList<DebugVisualiserCell> Cells)
{
    /// <summary>True when any cell contains the filter text, ignoring case.</summary>
    public bool Matches(string filter) => filter.Length == 0 || Cells.Any(cell => cell.Text.Contains(filter, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Builds the table visualiser's columns and rows from items and the members the debugger listed for them.</summary>
public static class DebugVisualiserTable
{
    /// <summary>At most this many columns of values besides the index: a wider table is not readable, and every column costs a read per row.</summary>
    public const int MaxColumns = 30;
    /// <summary>
    /// The position column is "#", a name no member can have, so a member called Index keeps its own column. A member
    /// called Value or Key shares the column of that name, and an object item shows its member there, not itself.
    /// </summary>
    public const string IndexColumn = "#", ValueColumn = "Value", KeyColumn = "Key";
    /// <summary>A cell shows at most this many characters; double-click a string to see all of it.</summary>
    public const int DisplayLength = 200;

    /// <summary>
    /// A dictionary has Key and Value. A list has its index, a Value column when any item is a string, number or null,
    /// and then the union of the object items' public members in the order the debugger gives them, from the first page only.
    /// </summary>
    public static IReadOnlyList<string> Columns(IReadOnlyList<DebugVisualiserItem> firstPage, bool isDictionary)
    {
        if (isDictionary) return [KeyColumn, ValueColumn];
        var columns = new List<string> { IndexColumn };
        if (firstPage.Count == 0 || firstPage.Any(item => item.Value.IsPrimitive)) columns.Add(ValueColumn);
        var seen = new HashSet<string>(columns, StringComparer.Ordinal);
        foreach (var item in firstPage)
            foreach (var member in PublicMembers(item.Members))
            {
                if (columns.Count > MaxColumns) return columns;
                if (seen.Add(member.Name)) columns.Add(member.Name);
            }
        return columns;
    }

    /// <summary>The cells of an item under the given columns; a member the item does not have is empty.</summary>
    public static DebugVisualiserRow Row(DebugVisualiserItem item, IReadOnlyList<string> columns)
    {
        var members = new Dictionary<string, DebugVisualiserValue>(StringComparer.Ordinal);
        foreach (var member in item.Members) members.TryAdd(member.Name, member);
        var cells = new DebugVisualiserCell[columns.Count];
        for (var index = 0; index < columns.Count; index++)
        {
            cells[index] = columns[index] switch
            {
                IndexColumn => Index(item.Index),
                KeyColumn when item.Key is { } key => Cell(key),
                ValueColumn => members.TryGetValue(ValueColumn, out var member) ? Cell(member) : Cell(item.Value),
                var name => members.TryGetValue(name, out var other) ? Cell(other) : DebugVisualiserCell.Empty
            };
        }
        return new(item.Index, cells);
    }

    private static DebugVisualiserCell Index(int index)
    {
        var text = index.ToString(CultureInfo.InvariantCulture);
        return new(text, text, null);
    }

    /// <summary>A string shows unescaped; anything else as the debugger prints it.</summary>
    public static DebugVisualiserCell Cell(DebugVisualiserValue value)
    {
        var text = DebugVisualiserClassifier.IsStringType(value.Type) && DebugVisualiserLiteral.Parse(value.Value) is { } literal ? literal.Text : value.Value;
        return new(text, OneLine(text), value);
    }

    /// <summary>
    /// The members a table shows as columns: what the program's own code would see from outside. netcoredbg lists
    /// fields, private ones included, then properties, so backing fields (<c>_name</c>, <c>m_name</c>) and the static
    /// members row are left out, and a field that only differs in case from a property listed after it gives way to it.
    /// </summary>
    public static IEnumerable<DebugVisualiserValue> PublicMembers(IEnumerable<DebugVisualiserValue> members)
    {
        var list = members.Where(member => member.Name.Length > 0 && member.Name != "Static members" && !member.Name.StartsWith('_') && !member.Name.StartsWith('<')
            && !member.Name.StartsWith("m_", StringComparison.Ordinal) && !member.Name.StartsWith('[') && !member.Name.Contains("k__BackingField", StringComparison.Ordinal)).ToList();
        var upper = new HashSet<string>(list.Where(member => char.IsUpper(member.Name[0])).Select(member => member.Name), StringComparer.OrdinalIgnoreCase);
        return list.Where(member => char.IsUpper(member.Name[0]) || !upper.Contains(member.Name));
    }

    /// <summary>One line of a value for a grid cell: line breaks and tabs become spaces, and a long value ends in an ellipsis.</summary>
    public static string OneLine(string text)
    {
        var shown = text.Length > DisplayLength ? text[..DisplayLength] : text;
        if (shown.AsSpan().IndexOfAny('\r', '\n', '\t') >= 0) shown = shown.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        return text.Length > DisplayLength ? shown + "…" : shown;
    }

    /// <summary>
    /// Orders cell texts as numbers when both are numbers, otherwise as text ignoring case. Empty cells go last in
    /// either direction, so a sort always starts with values.
    /// </summary>
    public static int Compare(string left, string right, bool descending = false)
    {
        var leftEmpty = left.Length == 0;
        var rightEmpty = right.Length == 0;
        if (leftEmpty || rightEmpty) return leftEmpty == rightEmpty ? 0 : leftEmpty ? 1 : -1;
        int order;
        if (double.TryParse(left, NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && double.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out var b))
            order = a.CompareTo(b);
        else
        {
            order = string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
            if (order == 0) order = string.CompareOrdinal(left, right);
        }
        return descending ? -order : order;
    }
}
