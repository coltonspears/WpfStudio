using System.Globalization;
using System.Text;

namespace WpfStudio.Api.Testing;

/// <summary>The two kinds of data file a collection run takes.</summary>
public enum ApiDataRunFormat { Csv, Json }

/// <summary>A data file that cannot be used, with the line of the problem counted from 1, or 0 for the file as a whole.</summary>
public sealed class ApiDataRunFileException(int line, string message) : FormatException(line > 0 ? $"Line {line.ToString(CultureInfo.InvariantCulture)}: {message}" : message)
{
    public int Line { get; } = line;
}

/// <summary>One row of a data file: one pass of the run, its values the variables of that pass.</summary>
public sealed class ApiDataRunRow(int index, int line, IReadOnlyList<string?> values)
{
    /// <summary>Where the row is among the file's rows, from 0. People see it as <see cref="Number"/>.</summary>
    public int Index { get; } = index;
    /// <summary>The row as people count it: the first row under the header is row 1.</summary>
    public int Number => Index + 1;
    /// <summary>The line of the file the row starts on, from 1.</summary>
    public int Line { get; } = line;
    /// <summary>The values in the order of the file's columns; null where a JSON item has no such property, so the variable is left to the environment.</summary>
    public IReadOnlyList<string?> Values { get; } = values;
}

/// <summary>
/// A CSV or JSON file whose rows drive a collection run, as Postman's Collection Runner takes one: each row is one
/// pass, and its columns are variables for that pass's requests. CSV is read as RFC 4180 describes it, with a header
/// row and a comma, semicolon or tab between values; JSON is a list of flat objects. Reading is bounded: a file over
/// <see cref="MaxBytes"/> is refused, and rows past <see cref="MaxRows"/> are left out with a warning.
/// </summary>
public sealed class ApiDataRunFile
{
    /// <summary>
    /// A run has at most <see cref="RunOptions.MaxIterations"/> passes, which is fewer than the 10,000 rows a data file
    /// could otherwise hold: a file gives no more rows than one run can send.
    /// </summary>
    public const int MaxRows = RunOptions.MaxIterations < 10_000 ? RunOptions.MaxIterations : 10_000;
    public const long MaxBytes = 10L * 1024 * 1024;
    /// <summary>A column of this name, in any letter case, is checked against each response's status.</summary>
    public const string ExpectedStatusColumn = "expectedStatus";
    /// <summary>What reports write in place of a value whose column name looks secret.</summary>
    public const string HiddenValue = "(hidden)";
    private static readonly string[] SecretWords = ["password", "secret", "token", "key"];

    /// <summary>The file's full path, or empty when the data did not come from a file.</summary>
    public string Path { get; init; } = "";
    public string Name => System.IO.Path.GetFileName(Path);
    public ApiDataRunFormat Format { get; init; }
    /// <summary>What separates CSV values: a comma, a semicolon or a tab, read from the header line.</summary>
    public char Separator { get; init; } = ',';
    public IReadOnlyList<string> Columns { get; init; } = [];
    public IReadOnlyList<ApiDataRunRow> Rows { get; init; } = [];
    /// <summary>Rows the file holds past <see cref="MaxRows"/>, which a run does not send.</summary>
    public int RowsLeftOut { get; init; }
    /// <summary>What was read in a way people may not expect, such as nested JSON used as text, or rows left out.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>The column named expectedStatus in any letter case, or -1.</summary>
    public int ExpectedStatusIndex
    {
        get
        {
            for (var i = 0; i < Columns.Count; i++)
                if (Columns[i].Equals(ExpectedStatusColumn, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }
    }

    /// <summary>"users.csv: 12 rows, 3 columns".</summary>
    public string Summary => $"{(Name.Length > 0 ? Name : "Data")}: {Count(Rows.Count, "row")}, {Count(Columns.Count, "column")}";

    /// <summary>A column whose name contains password, secret, token or key: its values are masked on screen and in every report.</summary>
    public static bool LooksSecret(string column) => SecretWords.Any(word => column.Contains(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>The row's value in the column as a report writes it: secret-looking columns as <see cref="HiddenValue"/>.</summary>
    public string? ReportValue(ApiDataRunRow row, int column) => row.Values[column] is not null && LooksSecret(Columns[column]) ? HiddenValue : row.Values[column];

    /// <summary>Reads a data file from disk. JSON is told by its extension or by starting with <c>[</c>; anything else is read as CSV.</summary>
    /// <exception cref="ApiDataRunFileException">The file is too big or malformed; the message says where and what to do.</exception>
    public static async Task<ApiDataRunFile> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("The data file is not there any more: " + path, path);
        if (info.Length > MaxBytes) throw TooBig(info.Name, info.Length);
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        // It may have grown since it was measured.
        if (bytes.LongLength > MaxBytes) throw TooBig(info.Name, bytes.LongLength);
        return Parse(bytes, System.IO.Path.GetFullPath(path));
    }

    /// <summary>Reads a data file's bytes; the format comes from the path's extension and the first character.</summary>
    public static ApiDataRunFile Parse(byte[] bytes, string path = "")
    {
        string text;
        // Byte order marks are honoured, so a file saved as UTF-16 by a spreadsheet reads as well as UTF-8.
        using (var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true)) text = reader.ReadToEnd();
        return Parse(text, FormatOf(path, text), path);
    }

    public static ApiDataRunFile Parse(string text, ApiDataRunFormat format, string path = "") =>
        format == ApiDataRunFormat.Json ? ApiDataRunJson.Read(text, path) : ApiDataRunCsv.Read(text, path);

    public static ApiDataRunFormat FormatOf(string path, string text)
    {
        var extension = System.IO.Path.GetExtension(path);
        if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase)) return ApiDataRunFormat.Json;
        if (extension.Equals(".csv", StringComparison.OrdinalIgnoreCase) || extension.Equals(".tsv", StringComparison.OrdinalIgnoreCase)) return ApiDataRunFormat.Csv;
        var first = text.AsSpan().TrimStart(" \t\r\n\uFEFF");
        return first.Length > 0 && first[0] == '[' ? ApiDataRunFormat.Json : ApiDataRunFormat.Csv;
    }

    internal static string Count(int count, string what) => count.ToString("N0", CultureInfo.CurrentCulture) + " " + what + (count == 1 ? "" : "s");

    internal static string RowsLeftOutWarning(int leftOut) =>
        $"Only the first {MaxRows.ToString("N0", CultureInfo.CurrentCulture)} rows are used: a run sends at most that many passes. {Count(leftOut, "more row")} {(leftOut == 1 ? "was" : "were")} left out; split the file to run them.";

    private static ApiDataRunFileException TooBig(string name, long length) =>
        new(0, $"{name} is {length / 1024d / 1024d:0.0} MB, and a data file can be at most {MaxBytes / 1024 / 1024} MB. Split it into smaller files.");
}
