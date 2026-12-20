namespace WpfStudio.Core.AppLogs;

/// <summary>What the first line of an entry says before its message.</summary>
/// <param name="MessageStart">Where the message begins in the line; the line's length when it continues on the next lines.</param>
public readonly record struct AppLogHead(DateTimeOffset? Time, bool HasOffset, AppLogLevel? Level, string? Category, string? EventId, int MessageStart);

/// <summary>
/// How each text format starts an entry, read from one line. Every method is allocation-light and safe to call for every
/// line of a large file: a category is the only string a head creates.
/// </summary>
public static class AppLogTextRules
{
    /// <summary>
    /// Whether <paramref name="line"/> starts an entry of <paramref name="format"/>, and what it says before its message.
    /// For JSON formats only a line that is not JSON reaches here; it stands alone as a plain entry.
    /// </summary>
    public static bool TryHead(AppLogFormat format, ReadOnlySpan<char> line, out AppLogHead head)
    {
        switch (format)
        {
            case AppLogFormat.SerilogText:
                return TrySerilog(line, out head);
            case AppLogFormat.MelSimple:
                return TryMelSimple(line, out head);
            case AppLogFormat.Pipe:
                return TryPipe(line, out head);
            case AppLogFormat.GenericText:
                return TryGeneric(line, out head);
            default:
                head = Plain(line);
                return true;
        }
    }

    /// <summary>A line read on its own: a timestamp at its start if it has one, and a level word near the start.</summary>
    public static AppLogHead Plain(ReadOnlySpan<char> line)
    {
        if (TryGeneric(line, out var head)) return head;
        return new(null, false, AppLogLevels.FindToken(line), null, null, 0);
    }

    /// <summary><c>2024-05-01 12:00:00.123 +02:00 [INF] Message</c>, with an optional <c>[Source.Context]</c> or <c>(Source.Context)</c> after the level.</summary>
    public static bool TrySerilog(ReadOnlySpan<char> line, out AppLogHead head)
    {
        head = default;
        if (!TryTimestamp(line, out var time, out bool hasOffset, out int at)) return false;
        while (at < line.Length && line[at] == ' ') at++;
        if (at + 5 > line.Length || line[at] != '[' || line[at + 4] != ']') return false;
        if (AppLogLevels.Parse(line.Slice(at + 1, 3)) is not { } level) return false;
        at += 5;
        if (at < line.Length && line[at] == ' ') at++;
        string? category = null;
        if (at < line.Length && line[at] is '[' or '(' && QualifiedNameEnd(line, at + 1) is var end and > 0 && end < line.Length && line[end] == (line[at] == '[' ? ']' : ')'))
        {
            category = line[(at + 1)..end].ToString();
            at = end + 1;
            if (at < line.Length && line[at] == ' ') at++;
        }
        head = new(time, hasOffset, level, category, null, at);
        return true;
    }

    /// <summary>
    /// <c>info: Category[0]</c> with the message on the next, indented lines, or after the bracket when the console wrote single lines.
    /// A timestamp may come first.
    /// </summary>
    public static bool TryMelSimple(ReadOnlySpan<char> line, out AppLogHead head)
    {
        head = default;
        DateTimeOffset? time = null;
        int at = 0;
        if (TryTimestamp(line, out var stamp, out bool hasOffset, out int stampEnd))
        {
            time = stamp;
            at = stampEnd;
            while (at < line.Length && line[at] == ' ') at++;
        }
        if (at + 6 > line.Length || line[at + 4] != ':' || line[at + 5] != ' ') return false;
        AppLogLevel? level = line.Slice(at, 4) switch
        {
            "trce" => AppLogLevel.Trace,
            "dbug" => AppLogLevel.Debug,
            "info" => AppLogLevel.Information,
            "warn" => AppLogLevel.Warning,
            "fail" => AppLogLevel.Error,
            "crit" => AppLogLevel.Fatal,
            _ => null,
        };
        if (level is null) return false;
        int categoryStart = at + 6;
        // The event id is the last "[digits]" of the line's head; a category may hold brackets of its own (generic types).
        int open = -1, close = -1;
        for (int index = categoryStart; index < line.Length; index++)
        {
            if (line[index] != '[') continue;
            int digits = index + 1;
            while (digits < line.Length && char.IsAsciiDigit(line[digits])) digits++;
            if (digits > index + 1 && digits < line.Length && line[digits] == ']')
            {
                open = index;
                close = digits;
                break;
            }
        }
        if (open < 0) return false;
        string category = line[categoryStart..open].Trim().ToString();
        string eventId = line[(open + 1)..close].ToString();
        int message = close + 1;
        if (message < line.Length && line[message] == ' ') message++;
        head = new(time, hasOffset, level, category.Length == 0 ? null : category, eventId, message);
        return true;
    }

    /// <summary><c>2024-05-01 12:00:00.1234|INFO|Logger|Message</c>; columns such as a thread id may stand between the time and the level.</summary>
    public static bool TryPipe(ReadOnlySpan<char> line, out AppLogHead head)
    {
        head = default;
        if (!TryTimestamp(line, out var time, out bool hasOffset, out int at)) return false;
        while (at < line.Length && line[at] == ' ') at++;
        if (at >= line.Length || line[at] != '|') return false;
        // The level is one of the next four columns; the logger is the column after it.
        int column = at + 1;
        for (int seen = 0; seen < 4 && column <= line.Length; seen++)
        {
            int next = line[column..].IndexOf('|');
            int end = next < 0 ? line.Length : column + next;
            if (AppLogLevels.Parse(line[column..end]) is { } level)
            {
                if (next < 0)
                {
                    head = new(time, hasOffset, level, null, null, line.Length);
                    return true;
                }
                int loggerStart = end + 1;
                int loggerEnd = line[loggerStart..].IndexOf('|');
                if (loggerEnd < 0)
                {
                    head = new(time, hasOffset, level, null, null, loggerStart);
                    return true;
                }
                var logger = line.Slice(loggerStart, loggerEnd).Trim();
                head = new(time, hasOffset, level, logger.Length == 0 ? null : logger.ToString(), null, loggerStart + loggerEnd + 1);
                return true;
            }
            if (next < 0) break;
            column = end + 1;
        }
        return false;
    }

    /// <summary>Any line that starts with a timestamp; its level is the first level word near the start.</summary>
    public static bool TryGeneric(ReadOnlySpan<char> line, out AppLogHead head)
    {
        head = default;
        if (!TryTimestamp(line, out var time, out bool hasOffset, out int at)) return false;
        var rest = line[at..];
        var level = AppLogLevels.FindToken(rest);
        int skip = 0;
        while (skip < rest.Length && rest[skip] is ' ' or '|' or '-' or ':' or ']' or '\t') skip++;
        head = new(time, hasOffset, level, null, null, at + skip);
        return true;
    }

    /// <summary>
    /// A timestamp at the start of a line, in brackets or not: <c>2024-05-01 12:00:00</c>, with <c>T</c> or a space, slashes or dashes, an optional
    /// fraction after a dot or a comma, and an optional zone (<c>Z</c>, <c>+02:00</c>, <c>+0200</c>). Without a zone the time is this machine's.
    /// </summary>
    public static bool TryTimestamp(ReadOnlySpan<char> line, out DateTimeOffset time, out bool hasOffset, out int length)
    {
        time = default;
        hasOffset = false;
        length = 0;
        int at = 0;
        bool bracket = line.Length > 0 && line[0] == '[';
        if (bracket) at = 1;
        if (line.Length < at + 19) return false;
        if (!Digits(line, at, 4, out int year) || line[at + 4] is not ('-' or '/') || !Digits(line, at + 5, 2, out int month) || line[at + 7] != line[at + 4]
            || !Digits(line, at + 8, 2, out int day) || line[at + 10] is not (' ' or 'T') || !Digits(line, at + 11, 2, out int hour) || line[at + 13] != ':'
            || !Digits(line, at + 14, 2, out int minute) || line[at + 16] != ':' || !Digits(line, at + 17, 2, out int second))
            return false;
        if (year < 1900 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || hour > 23 || minute > 59 || second > 59) return false;
        at += 19;
        long ticks = 0;
        if (at + 1 < line.Length && line[at] is '.' or ',' && char.IsAsciiDigit(line[at + 1]))
        {
            at++;
            int digits = 0;
            while (at < line.Length && char.IsAsciiDigit(line[at]))
            {
                if (digits < 7)
                {
                    ticks = ticks * 10 + (line[at] - '0');
                    digits++;
                }
                at++;
            }
            for (; digits < 7; digits++) ticks *= 10;
        }
        var clock = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified).AddTicks(ticks);
        // A zone right after the time, or after one space.
        int zone = at < line.Length && line[at] == ' ' ? at + 1 : at;
        TimeSpan? offset = null;
        if (zone < line.Length && line[zone] is 'Z' or 'z' && (zone + 1 == line.Length || !char.IsLetterOrDigit(line[zone + 1])))
        {
            offset = TimeSpan.Zero;
            at = zone + 1;
        }
        else if (zone + 3 <= line.Length && line[zone] is '+' or '-' && Digits(line, zone + 1, 2, out int offsetHours))
        {
            int end = zone + 3, offsetMinutes = 0;
            if (end < line.Length && line[end] == ':' && Digits(line, end + 1, 2, out int withColon))
            {
                end += 3;
                offsetMinutes = withColon;
            }
            else if (Digits(line, end, 2, out int withoutColon))
            {
                end += 2;
                offsetMinutes = withoutColon;
            }
            if (offsetHours <= 14 && offsetMinutes < 60 && (end == line.Length || !char.IsAsciiDigit(line[end])))
            {
                var span = new TimeSpan(offsetHours, offsetMinutes, 0);
                offset = line[zone] == '-' ? -span : span;
                at = end;
            }
        }
        if (bracket)
        {
            if (at >= line.Length || line[at] != ']') return false;
            at++;
        }
        try
        {
            time = offset is { } known ? new DateTimeOffset(clock, known) : new DateTimeOffset(DateTime.SpecifyKind(clock, DateTimeKind.Local));
        }
        catch (ArgumentException)
        {
            return false;
        }
        hasOffset = offset is not null;
        length = at;
        return true;
    }

    /// <summary>Whether a line opens a .NET exception: <c>System.InvalidOperationException: message</c>, or a frame <c>at Type.Method()</c>.</summary>
    public static bool StartsException(ReadOnlySpan<char> line)
    {
        var text = line.TrimStart();
        if (text.StartsWith("---> ", StringComparison.Ordinal)) return true;
        if (text.StartsWith("at ", StringComparison.Ordinal)) return QualifiedNameEnd(text, 3) is var method and > 0 && method < text.Length && text[method] is '(' or '[';
        int end = QualifiedNameEnd(text, 0);
        if (end <= 0) return false;
        var name = text[..end];
        return (name.EndsWith("Exception", StringComparison.Ordinal) || name.EndsWith("Error", StringComparison.Ordinal)) && name.Contains('.')
            && (end == text.Length || text[end] == ':');
    }

    /// <summary>The end of a dotted .NET name starting at <paramref name="start"/>, or -1 when there is none with at least one dot.</summary>
    private static int QualifiedNameEnd(ReadOnlySpan<char> text, int start)
    {
        int at = start;
        bool dot = false;
        if (at >= text.Length || !(char.IsLetter(text[at]) || text[at] == '_')) return -1;
        while (at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] is '_' or '.' or '`' or '+' or '<' or '>'))
        {
            if (text[at] == '.') dot = true;
            at++;
        }
        return dot && text[at - 1] != '.' ? at : -1;
    }

    private static bool Digits(ReadOnlySpan<char> text, int start, int count, out int value)
    {
        value = 0;
        if (start + count > text.Length) return false;
        for (int index = start; index < start + count; index++)
        {
            if (!char.IsAsciiDigit(text[index])) return false;
            value = value * 10 + (text[index] - '0');
        }
        return true;
    }
}
