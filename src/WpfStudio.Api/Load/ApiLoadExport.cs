using System.Globalization;
using System.Text;

namespace WpfStudio.Api.Load;

/// <summary>A load run as a Markdown summary for a pull request or a ticket, and as CSV for a spreadsheet.</summary>
public static class ApiLoadExport
{
    /// <summary>A heading line, the verdict, and a table with the totals and, when every request ran, a row per request; then status codes and failures.</summary>
    public static string ToMarkdown(ApiLoadSnapshot snapshot, string? comparison = null)
    {
        var builder = new StringBuilder();
        builder.Append("### Load run: ").Append(Cell(snapshot.Title)).Append('\n').Append('\n');
        builder.Append(Cell(snapshot.Plan.Describe())).Append(" · ").Append(ApiLoadText.Span(Round(snapshot.Elapsed))).Append(" in all");
        if (snapshot.Stopped) builder.Append(" · stopped early");
        builder.Append('\n').Append('\n');
        if (snapshot.Verdict.Passed is not null) builder.Append("**").Append(Cell(snapshot.Verdict.Text)).Append("**").Append('\n').Append('\n');
        if (!string.IsNullOrEmpty(comparison)) builder.Append(Cell(comparison)).Append('\n').Append('\n');
        builder.Append("| Request | Requests | Per second | Errors | Median | 90th | 95th | 99th | Slowest |\n");
        builder.Append("|---|---:|---:|---:|---:|---:|---:|---:|---:|\n");
        foreach (var row in new[] { snapshot.Totals }.Concat(snapshot.Requests))
        {
            var name = row.Method.Length > 0 ? row.Method + " " + row.Name : row.Name;
            builder.Append("| ").Append(Cell(name))
                .Append(" | ").Append(ApiLoadText.Count(row.Completed))
                .Append(" | ").Append(ApiLoadText.Rate(row.RequestsPerSecond))
                .Append(" | ").Append(ApiLoadText.Percent(row.ErrorRate))
                .Append(" | ").Append(Time(row, row.Median))
                .Append(" | ").Append(Time(row, row.Percentile90))
                .Append(" | ").Append(Time(row, row.Percentile95))
                .Append(" | ").Append(Time(row, row.Percentile99))
                .Append(" | ").Append(Time(row, row.Slowest))
                .Append(" |\n");
        }
        if (snapshot.Totals.StatusCodes.Count > 0)
            builder.Append('\n').Append("Status codes: ").Append(string.Join(", ", snapshot.Totals.StatusCodes.Select(count => Cell(count.Label) + " × " + ApiLoadText.Count(count.Count)))).Append('\n');
        if (snapshot.Totals.Failures.Count > 0)
            builder.Append('\n').Append("Failures: ").Append(string.Join(", ", snapshot.Totals.Failures.Select(count => Cell(count.Label) + " × " + ApiLoadText.Count(count.Count)))).Append('\n');
        return builder.ToString();

        static string Time(ApiLoadFigures row, double value) => row.Timed == 0 ? "–" : ApiLoadText.Milliseconds(value);
    }

    /// <summary>
    /// Two tables, one after the other: the totals (and a row per request), then the per-second series. Numbers are
    /// written without units or grouping and with a full stop for decimals, whatever the culture, so a spreadsheet
    /// reads them as numbers. Times are left empty where no response arrived in full: 0 would read as instant.
    /// </summary>
    public static string ToCsv(ApiLoadSnapshot snapshot)
    {
        var builder = new StringBuilder();
        Line(builder, "Request", "Method", "Requests", "Errors", "Error rate (%)", "Cut off", "Requests per second", "Median (ms)", "90th percentile (ms)", "95th percentile (ms)", "99th percentile (ms)", "Slowest (ms)", "Bytes", "Timed responses", "Not checked");
        foreach (var row in new[] { snapshot.Totals }.Concat(snapshot.Requests))
            Line(builder, row.Name, row.Method, Number(row.Completed), Number(row.Errors), Number(row.ErrorRate), Number(row.Cancelled), Number(row.RequestsPerSecond),
                Time(row.Timed, row.Median), Time(row.Timed, row.Percentile90), Time(row.Timed, row.Percentile95), Time(row.Timed, row.Percentile99), Time(row.Timed, row.Slowest),
                Number(row.Bytes), Number(row.Timed), Number(row.Unchecked));
        builder.Append("\r\n");
        Line(builder, "Second", "Requests", "Errors", "95th percentile (ms)");
        foreach (var second in snapshot.Seconds)
            Line(builder, Number(second.Second), Number(second.Requests), Number(second.Errors), Time(second.Timed, second.Percentile95));
        return builder.ToString();
    }

    /// <summary>
    /// A CSV cell: quoted when it holds a comma, a quote or a line break, and with a leading apostrophe when it starts
    /// with = + - @, a tab or a carriage return, so a spreadsheet shows a request named "=HYPERLINK(...)" as text rather
    /// than running it as a formula.
    /// </summary>
    public static string CsvCell(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    private static void Line(StringBuilder builder, params string[] cells) => builder.AppendJoin(',', cells.Select(CsvCell)).Append("\r\n");

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Number(double value) => Math.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture);
    private static string Time(long timed, double milliseconds) => timed == 0 ? "" : Number(milliseconds);

    /// <summary>Text that cannot break a table row or start a block: pipes escaped, line breaks as spaces.</summary>
    private static string Cell(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("|", "\\|", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' ');

    private static TimeSpan Round(TimeSpan span) => span < TimeSpan.FromSeconds(1) ? span : TimeSpan.FromSeconds(Math.Round(span.TotalSeconds));
}
