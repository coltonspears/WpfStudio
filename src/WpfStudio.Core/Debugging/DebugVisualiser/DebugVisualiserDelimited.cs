using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Debugging.DebugVisualiser;

/// <summary>Writes a table as tab-separated text for pasting, or as CSV for a spreadsheet.</summary>
public static class DebugVisualiserDelimited
{
    /// <summary>
    /// Tab-separated with a header line, lines ending in CRLF as spreadsheets paste them. A tab or line break inside a
    /// value would start a new cell or row, so it becomes a space.
    /// </summary>
    public static string ToTabSeparated(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows)
    {
        var text = new StringBuilder();
        AppendLine(text, headers, '\t', TabField);
        foreach (var row in rows) AppendLine(text, row, '\t', TabField);
        return text.ToString();
    }

    /// <summary>
    /// RFC 4180 CSV with a header line: every field quoted and inner quotes doubled, so commas and line breaks stay inside
    /// their cell whatever the reader's list separator. Values are exported as text, never as formulas.
    /// </summary>
    public static string ToCsv(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows)
    {
        var text = new StringBuilder();
        AppendLine(text, headers, ',', CsvField);
        foreach (var row in rows) AppendLine(text, row, ',', CsvField);
        return text.ToString();
    }

    /// <summary>
    /// One quoted CSV field. A value a spreadsheet would run as a formula (starting with <c>=</c>, <c>+</c>, <c>-</c>,
    /// <c>@</c>, a tab or a carriage return) gets a leading apostrophe, as OWASP advises; a plain number such as
    /// <c>-5</c> or <c>+1.5</c> is left alone, since it cannot run anything and should stay a number.
    /// </summary>
    public static string CsvField(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' && !IsNumber(value)) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private static string TabField(string value) =>
        value.AsSpan().IndexOfAny('\t', '\r', '\n') < 0 ? value : value.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    private static bool IsNumber(string value) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    private static void AppendLine(StringBuilder text, IReadOnlyList<string> fields, char separator, Func<string, string> field)
    {
        for (var index = 0; index < fields.Count; index++)
        {
            if (index > 0) text.Append(separator);
            text.Append(field(fields[index]));
        }
        text.Append("\r\n");
    }
}
