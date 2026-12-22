using System.Text;

namespace WpfStudio.Api.Testing;

/// <summary>
/// CSV as RFC 4180 describes it, and as spreadsheets save it: a header row that names the columns, a value in double
/// quotes when it holds the separator, a quote (doubled) or a line break, and CRLF or LF between rows. The separator
/// is a comma, a semicolon (spreadsheets in many European languages) or a tab, whichever the header line holds most of.
/// A quote inside a value that does not start with one is kept as typed, as spreadsheets do. Blank lines are skipped.
/// </summary>
internal static class ApiDataRunCsv
{
    public static ApiDataRunFile Read(string text, string path)
    {
        var separator = DetectSeparator(text);
        var reader = new Reader(text, separator);
        if (reader.Next() is not { } header) throw new ApiDataRunFileException(1, "The file is empty. Its first line names the columns, such as email,password, and each line under it is one row.");
        var columns = header.Fields.Select(field => field.Trim()).ToArray();
        for (var i = 0; i < columns.Length; i++)
        {
            if (columns[i].Length > 0) continue;
            throw new ApiDataRunFileException(header.Line, i == columns.Length - 1 && columns.Length > 1
                ? $"The last column has no name. Name it, or remove the {Name(separator)} at the end of the line."
                : $"Column {i + 1} has no name. The first line names every column, such as email,password.");
        }
        if (columns.GroupBy(column => column, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice)
            throw new ApiDataRunFileException(header.Line, $"Two columns are named \"{twice.Key}\". Give each column its own name: each becomes a variable.");

        var rows = new List<ApiDataRunRow>();
        var total = 0;
        while (reader.Next() is { } record)
        {
            if (record.Fields.Length != columns.Length)
                throw new ApiDataRunFileException(record.Line, $"This row has {ApiDataRunFile.Count(record.Fields.Length, "value")}, and the first line names {ApiDataRunFile.Count(columns.Length, "column")}."
                    + (record.Fields.Length > columns.Length ? $" Put a value that holds a {Name(separator)} in double quotes." : " Leave a value empty rather than out: two separators in a row."));
            total++;
            if (rows.Count < ApiDataRunFile.MaxRows) rows.Add(new ApiDataRunRow(rows.Count, record.Line, record.Fields));
        }
        return new ApiDataRunFile
        {
            Path = path, Format = ApiDataRunFormat.Csv, Separator = separator, Columns = columns, Rows = rows, RowsLeftOut = total - rows.Count,
            Warnings = total > rows.Count ? [ApiDataRunFile.RowsLeftOutWarning(total - rows.Count)] : [],
        };
    }

    /// <summary>The separator the header line uses most, outside quotes: a comma unless semicolons or tabs outnumber commas.</summary>
    public static char DetectSeparator(string text)
    {
        int commas = 0, semicolons = 0, tabs = 0;
        var quoted = false;
        var started = false;
        foreach (var c in text)
        {
            if (c == '"')
            {
                quoted = !quoted;
                started = true;
                continue;
            }
            if (quoted) continue;
            // Blank lines before the header do not end it.
            if (c is '\r' or '\n')
            {
                if (started) break;
                continue;
            }
            if (c == ',') commas++;
            else if (c == ';') semicolons++;
            else if (c == '\t') tabs++;
            if (!char.IsWhiteSpace(c) && c != '\uFEFF') started = true;
        }
        return semicolons > commas && semicolons >= tabs ? ';' : tabs > commas && tabs > semicolons ? '\t' : ',';
    }

    public static string Name(char separator) => separator switch { ';' => "semicolon", '\t' => "tab", _ => "comma" };

    private sealed class Reader(string text, char separator)
    {
        private int _at = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;
        private int _line = 1;

        /// <summary>The next row's values and the line it starts on, skipping blank lines; null at the end of the text.</summary>
        public (int Line, string[] Fields)? Next()
        {
            while (_at < text.Length)
            {
                var start = _line;
                var fields = new List<string>();
                var quoted = false;
                while (true)
                {
                    var (field, wasQuoted) = Field();
                    fields.Add(field);
                    quoted |= wasQuoted;
                    if (_at < text.Length && text[_at] == separator)
                    {
                        _at++;
                        continue;
                    }
                    EndOfLine();
                    break;
                }
                if (!quoted && fields.Count == 1 && string.IsNullOrWhiteSpace(fields[0])) continue;
                return (start, fields.ToArray());
            }
            return null;
        }

        private (string Value, bool Quoted) Field()
        {
            if (_at >= text.Length || text[_at] != '"')
            {
                var start = _at;
                while (_at < text.Length && text[_at] != separator && text[_at] is not ('\r' or '\n')) _at++;
                return (text[start.._at], false);
            }
            var opened = _line;
            _at++;
            var value = new StringBuilder();
            while (true)
            {
                if (_at >= text.Length)
                    throw new ApiDataRunFileException(opened, "A value starts with a double quote here and is never closed. Add the closing quote, and write a quote inside a value as two (\"\").");
                var c = text[_at];
                if (c == '"')
                {
                    if (_at + 1 < text.Length && text[_at + 1] == '"')
                    {
                        value.Append('"');
                        _at += 2;
                        continue;
                    }
                    _at++;
                    break;
                }
                // A line break inside quotes is part of the value; the row still counts the lines it spans.
                if (c == '\n' || (c == '\r' && (_at + 1 >= text.Length || text[_at + 1] != '\n'))) _line++;
                value.Append(c);
                _at++;
            }
            // Spaces after the closing quote are forgiven; anything else means the quotes were not meant as quoting.
            while (_at < text.Length && text[_at] is ' ' or '\t' && text[_at] != separator) _at++;
            if (_at < text.Length && text[_at] != separator && text[_at] is not ('\r' or '\n'))
                throw new ApiDataRunFileException(_line, $"\"{text[_at]}\" follows a closing double quote where a {Name(separator)} or the end of the line should be. Put the whole value in double quotes, and write a quote inside it as two (\"\").");
            return (value.ToString(), true);
        }

        private void EndOfLine()
        {
            if (_at >= text.Length) return;
            if (text[_at] == '\r') _at++;
            if (_at < text.Length && text[_at] == '\n') _at++;
            _line++;
        }
    }
}
