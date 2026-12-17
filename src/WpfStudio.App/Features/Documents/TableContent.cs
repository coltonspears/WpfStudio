using System.Globalization;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Features.Documents;

/// <param name="Index">Its place in a row's cells.</param>
/// <param name="Length">The number of characters its longest value shows, as far as was looked.</param>
/// <param name="IsNumeric">Its values are numbers, which read best aligned to the right.</param>
public sealed record TableColumn(int Index, string Name, int Length, bool IsNumeric);

/// <summary>What the table view shows of a .csv or .tsv file.</summary>
public sealed record TableContent(IReadOnlyList<TableColumn> Columns, IReadOnlyList<DelimitedRow> Rows)
{
    public const int MaximumColumns = 200;
    /// <summary>How many rows are looked at to size the columns.</summary>
    private const int SampleRows = 200;

    public static TableContent Create(DelimitedTable table, bool hasHeader)
    {
        var header = hasHeader && table.Rows.Count > 0 ? table.Rows[0] : null;
        IReadOnlyList<DelimitedRow> rows = header is null ? table.Rows : [.. table.Rows.Skip(1)];
        var sample = rows.Take(SampleRows).ToArray();
        return new([.. Enumerable.Range(0, Math.Min(table.ColumnCount, MaximumColumns)).Select(index =>
        {
            var name = header is null || string.IsNullOrWhiteSpace(header[index]) ? $"Column {index + 1}" : header[index].Trim();
            var values = sample.Select(row => row[index]).Where(value => value.Length > 0).ToArray();
            return new TableColumn(index, name, values.Select(value => value.Length).Append(name.Length).Max(), values.Length > 0 && values.All(IsNumber));
        })], rows);
    }

    private static bool IsNumber(string value) =>
        double.TryParse(value.AsSpan().TrimEnd('%'), NumberStyles.Float | NumberStyles.AllowThousands | NumberStyles.AllowCurrencySymbol, CultureInfo.InvariantCulture, out _)
        || double.TryParse(value.AsSpan().TrimEnd('%'), NumberStyles.Float | NumberStyles.AllowThousands | NumberStyles.AllowCurrencySymbol, CultureInfo.CurrentCulture, out _);
}
