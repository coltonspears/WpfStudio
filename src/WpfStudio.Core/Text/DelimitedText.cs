using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Text;

/// <param name="Line">The one-based line of the file the row starts on; a quoted value can span several.</param>
public sealed record DelimitedRow(IReadOnlyList<string> Cells, int Line)
{
    /// <summary>The value in a column, or nothing where the row is shorter than others.</summary>
    public string this[int column] => column < Cells.Count ? Cells[column] : "";
}

/// <summary>The rows of a .csv or .tsv file.</summary>
/// <param name="ColumnCount">The number of cells in the longest row.</param>
/// <param name="HasHeader">The first row reads like names for the columns. It is a guess, since nothing in the file says so.</param>
/// <param name="IsCut">There are more rows in the file than were asked for.</param>
/// <param name="HasUnclosedQuote">The text ends inside a quoted value, which usually means that a quote is missing further up.</param>
public sealed record DelimitedTable(IReadOnlyList<DelimitedRow> Rows, int ColumnCount, char Delimiter, bool HasHeader, bool IsCut, bool HasUnclosedQuote)
{
    public static DelimitedTable Empty { get; } = new([], 0, ',', false, false, false);
}

/// <summary>
/// Reads comma-separated text as RFC 4180 describes it, and the variations found in practice: other separators, rows of
/// different lengths, blank lines, and quotes in the middle of a value.
/// </summary>
public static class DelimitedText
{
    private static readonly char[] Delimiters = [',', ';', '\t', '|'];
    /// <summary>How much of the text is read to find out which character separates the values.</summary>
    private const int SampleLength = 64 * 1024, SampleRows = 50;

    public static DelimitedTable Parse(string text, char? delimiter = null, int maximumRows = int.MaxValue, CancellationToken cancel = default)
    {
        int start = text.StartsWith('\uFEFF') ? 1 : 0, line = 1;
        // Excel writes the separator on a line of its own when it is not the one the reader would expect.
        if (text.AsSpan(start).StartsWith("sep=", StringComparison.OrdinalIgnoreCase) && text.Length > start + 5 && text[start + 5] is '\r' or '\n')
        {
            delimiter = text[start + 4];
            start += text[start + 5] == '\r' && text.Length > start + 6 && text[start + 6] == '\n' ? 7 : 6;
            line = 2;
        }
        var separator = delimiter ?? Detect(text, start, cancel);
        var (rows, isCut, isUnclosed) = Read(text, start, text.Length, line, separator, maximumRows, cancel);
        return new(rows, rows.Count == 0 ? 0 : rows.Max(row => row.Cells.Count), separator, LooksLikeHeader(rows), isCut, isUnclosed);
    }

    /// <summary>
    /// The separator that gives the most rows the same number of values, and of those the one that gives the most values.
    /// With none that gives more than one value it is a comma.
    /// </summary>
    private static char Detect(string text, int start, CancellationToken cancel)
    {
        var (best, bestScore) = (',', 0.0);
        var end = Math.Min(text.Length, start + SampleLength);
        foreach (var candidate in Delimiters)
        {
            var (rows, _, _) = Read(text, start, end, 1, candidate, SampleRows, cancel);
            // The sample may have ended in the middle of a row.
            if (end < text.Length && rows.Count > 1) rows.RemoveAt(rows.Count - 1);
            if (rows.Count == 0) continue;
            var usual = rows.GroupBy(row => row.Cells.Count).OrderByDescending(group => group.Count()).ThenByDescending(group => group.Key).First();
            if (usual.Key < 2) continue;
            var score = (double)usual.Count() / rows.Count + Math.Min(usual.Key, 100) / 1000.0;
            if (score > bestScore) (best, bestScore) = (candidate, score);
        }
        return best;
    }

    private static (List<DelimitedRow> Rows, bool IsCut, bool IsUnclosed) Read(string text, int at, int end, int line, char delimiter, int maximumRows, CancellationToken cancel)
    {
        var rows = new List<DelimitedRow>();
        var cells = new List<string>();
        var value = new StringBuilder();
        while (at < end)
        {
            if (rows.Count % 1024 == 0) cancel.ThrowIfCancellationRequested();
            if (rows.Count >= maximumRows) return (rows, true, false);
            var first = line;
            cells.Clear();
            while (true)
            {
                string cell;
                if (at < end && text[at] == '"')
                {
                    // Up to the closing quote everything is the value, line breaks too. Two quotes are one.
                    value.Clear();
                    for (at++; ; at++)
                    {
                        if (at >= end)
                        {
                            cells.Add(value.ToString());
                            rows.Add(new(cells.ToArray(), first));
                            return (rows, false, true);
                        }
                        if (text[at] == '"')
                        {
                            if (at + 1 < end && text[at + 1] == '"') at++; else break;
                        }
                        else if (text[at] == '\n' || (text[at] == '\r' && !(at + 1 < end && text[at + 1] == '\n'))) line++;
                        value.Append(text[at]);
                    }
                    var rest = ++at;
                    at = EndOfValue(rest);
                    // Nothing should follow the closing quote; what does is kept, so that it can be seen.
                    cell = value.Append(text, rest, at - rest).ToString();
                }
                else
                {
                    var begin = at;
                    at = EndOfValue(at);
                    cell = text[begin..at];
                }
                cells.Add(cell);
                if (at < end && text[at] == delimiter)
                {
                    at++;
                    continue;
                }
                break;
            }
            if (at < end)
            {
                at += text[at] == '\r' && at + 1 < end && text[at + 1] == '\n' ? 2 : 1;
                line++;
            }
            // A blank line is no row, rather than a row with one empty value.
            if (cells.Count > 1 || cells[0].Length > 0) rows.Add(new(cells.ToArray(), first));
        }
        return (rows, false, false);

        int EndOfValue(int from) => text.AsSpan(from, end - from).IndexOfAny(delimiter, '\r', '\n') is >= 0 and var length ? from + length : end;
    }

    /// <summary>Names are filled in, all different, and not numbers or dates.</summary>
    private static bool LooksLikeHeader(List<DelimitedRow> rows)
    {
        if (rows.Count < 2 || rows[0].Cells.Count == 0) return false;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return rows[0].Cells.All(cell => !string.IsNullOrWhiteSpace(cell) && names.Add(cell.Trim())
            && !double.TryParse(cell, NumberStyles.Any, CultureInfo.InvariantCulture, out _) && !DateTime.TryParse(cell, CultureInfo.InvariantCulture, out _));
    }
}
