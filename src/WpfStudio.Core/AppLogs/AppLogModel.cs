using System.Globalization;

namespace WpfStudio.Core.AppLogs;

/// <summary>The six levels every logging library maps to: Serilog's Verbose is Trace, Microsoft's Critical is Fatal.</summary>
public enum AppLogLevel : byte { Trace, Debug, Information, Warning, Error, Fatal }

/// <summary>How a log file is written, as <see cref="AppLogFormatDetector"/> recognises it from its first lines.</summary>
public enum AppLogFormat
{
    /// <summary>Lines without a timestamp: each line is an entry.</summary>
    Plain,
    /// <summary>A line that starts with a timestamp starts an entry; lines without one continue it.</summary>
    GenericText,
    /// <summary>Serilog's default file template: <c>2024-05-01 12:00:00.123 +02:00 [INF] Message</c>.</summary>
    SerilogText,
    /// <summary>The simple console format of Microsoft.Extensions.Logging: <c>info: Category[0]</c>, then the message indented.</summary>
    MelSimple,
    /// <summary>NLog's and log4net's pipe layouts: <c>2024-05-01 12:00:00.1234|INFO|Logger|Message</c>.</summary>
    Pipe,
    /// <summary>Serilog's compact JSON (CLEF): <c>@t</c>, <c>@m</c>, <c>@mt</c>, <c>@l</c>, <c>@x</c>.</summary>
    Clef,
    /// <summary>Serilog's JsonFormatter: <c>Timestamp</c>, <c>Level</c>, <c>MessageTemplate</c>, <c>Properties</c>.</summary>
    SerilogJson,
    /// <summary>The JSON console format of Microsoft.Extensions.Logging: <c>Timestamp</c>, <c>LogLevel</c>, <c>Category</c>, <c>State</c>.</summary>
    MelJson,
    /// <summary>JSON lines with common names: <c>time</c>, <c>level</c>, <c>message</c>, <c>logger</c>.</summary>
    GenericJson,
}

/// <summary>A property of an entry, as text. Values of structured properties are their JSON.</summary>
public sealed record AppLogProperty(string Name, string Value);

/// <summary>
/// One entry of a log file, read in full. <see cref="Line"/> is 1-based; <see cref="Offset"/> and <see cref="Length"/> are in bytes.
/// <see cref="TimeHasOffset"/> is false when the file wrote a clock time without its offset: <see cref="Time"/> then assumes this machine's zone.
/// </summary>
public sealed record AppLogEntry(int Index, int Line, long Offset, int Length, DateTimeOffset? Time, bool TimeHasOffset, AppLogLevel Level, string? Category,
    string Message, string? Template, string? Exception, IReadOnlyList<AppLogProperty> Properties, string? EventId, bool IsJson, string Raw)
{
    /// <summary>The message's first line, for a row.</summary>
    public string FirstLine => Message.IndexOfAny(['\r', '\n']) is var end and >= 0 ? Message[..end] : Message;

    /// <summary>The entry as one would paste it into an issue: time, level, category, message, then the properties and the exception.</summary>
    public string ToText()
    {
        var text = new System.Text.StringBuilder();
        if (Time is { } time) text.Append(time.ToString(TimeHasOffset ? "yyyy-MM-dd HH:mm:ss.fff zzz" : "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append(' ');
        text.Append('[').Append(AppLogLevels.Short(Level)).Append(']');
        if (!string.IsNullOrEmpty(Category)) text.Append(' ').Append(Category);
        text.Append(' ').Append(Message);
        foreach (var property in Properties) text.Append(Environment.NewLine).Append("  ").Append(property.Name).Append(" = ").Append(property.Value);
        if (!string.IsNullOrEmpty(Exception)) text.Append(Environment.NewLine).Append(Exception);
        return text.ToString();
    }
}

/// <summary>Level names as the libraries write them, and as rows show them.</summary>
public static class AppLogLevels
{
    public static IReadOnlyList<AppLogLevel> All { get; } = [AppLogLevel.Trace, AppLogLevel.Debug, AppLogLevel.Information, AppLogLevel.Warning, AppLogLevel.Error, AppLogLevel.Fatal];

    /// <summary>
    /// A level from any of its spellings: TRACE, VERBOSE, VRB, TRC, TRCE; DEBUG, DBG, DBUG; INFO, INFORMATION, INF; WARN, WARNING, WRN;
    /// ERROR, ERR, FAIL; FATAL, CRITICAL, CRIT, FTL, CRT. Case does not matter. Null for anything else.
    /// </summary>
    public static AppLogLevel? Parse(ReadOnlySpan<char> name)
    {
        name = name.Trim();
        if (name.Length is < 3 or > 11) return null;
        Span<char> upper = stackalloc char[name.Length];
        name.ToUpperInvariant(upper);
        return upper switch
        {
            "TRACE" or "VERBOSE" or "VRB" or "TRC" or "TRCE" => AppLogLevel.Trace,
            "DEBUG" or "DBG" or "DBUG" => AppLogLevel.Debug,
            "INFO" or "INFORMATION" or "INF" => AppLogLevel.Information,
            "WARN" or "WARNING" or "WRN" => AppLogLevel.Warning,
            "ERROR" or "ERR" or "FAIL" => AppLogLevel.Error,
            "FATAL" or "CRITICAL" or "CRIT" or "FTL" or "CRT" => AppLogLevel.Fatal,
            _ => null,
        };
    }

    /// <summary>The three letters Serilog writes: TRC, DBG, INF, WRN, ERR, FTL.</summary>
    public static string Short(AppLogLevel level) => level switch
    {
        AppLogLevel.Trace => "TRC",
        AppLogLevel.Debug => "DBG",
        AppLogLevel.Information => "INF",
        AppLogLevel.Warning => "WRN",
        AppLogLevel.Error => "ERR",
        _ => "FTL",
    };

    /// <summary>The level as a word, for a person: Trace, Debug, Information, Warning, Error, Fatal.</summary>
    public static string Name(AppLogLevel level) => level.ToString();

    /// <summary>
    /// The first level word among the first words of a line, for text that names its level anywhere near the start.
    /// Only whole words count, so "Informational" or "errors" are not levels.
    /// </summary>
    public static AppLogLevel? FindToken(ReadOnlySpan<char> text, int words = 8)
    {
        int position = 0, seen = 0;
        while (position < text.Length && seen < words)
        {
            while (position < text.Length && !char.IsLetter(text[position])) position++;
            int start = position;
            while (position < text.Length && char.IsLetter(text[position])) position++;
            if (position == start) break;
            seen++;
            // A level word stands alone: "[ERROR]", "ERROR:", " error " but not "error-handling".
            if ((start == 0 || !char.IsLetterOrDigit(text[start - 1])) && (position == text.Length || !char.IsLetterOrDigit(text[position]) && text[position] != '-')
                && Parse(text[start..position]) is { } level && IsLevelWord(text[start..position]))
                return level;
        }
        return null;
    }

    /// <summary>Short spellings count only in capitals ("INF", "ERR"); the full words count in any case.</summary>
    private static bool IsLevelWord(ReadOnlySpan<char> word)
    {
        if (word.Length > 4) return true;
        foreach (char c in word) if (!char.IsUpper(c)) return word.Equals("info", StringComparison.OrdinalIgnoreCase) || word.Equals("warn", StringComparison.OrdinalIgnoreCase)
            || word.Equals("fail", StringComparison.Ordinal) || word.Equals("crit", StringComparison.Ordinal) || word.Equals("dbug", StringComparison.Ordinal) || word.Equals("trce", StringComparison.Ordinal);
        return true;
    }
}
