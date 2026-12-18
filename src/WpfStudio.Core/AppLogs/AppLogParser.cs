using System.Text;

namespace WpfStudio.Core.AppLogs;

/// <summary>Which format a log file is written in, from a sample of its first lines.</summary>
public static class AppLogFormatDetector
{
    /// <summary>How many lines of a file's start the detection reads.</summary>
    public const int SampleLines = 200;

    /// <summary>
    /// The format most of the sample's lines are written in. JSON lines win when they are at least as many as the lines of any
    /// text format; among text formats the most specific wins when it explains most of the lines a timestamp starts, so a
    /// banner or a stray line does not change the answer. Lines that fit nothing count for nothing, and a sample of only such
    /// lines is <see cref="AppLogFormat.Plain"/>.
    /// </summary>
    public static AppLogFormat Detect(IEnumerable<string> lines)
    {
        var json = new Dictionary<AppLogFormat, int>();
        int jsonLines = 0, serilog = 0, mel = 0, pipe = 0, generic = 0;
        foreach (string line in lines.Take(SampleLines))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.TrimStart().StartsWith('{') && AppLogJson.Classify(Encoding.UTF8.GetBytes(line)) is { } kind)
            {
                json[kind] = json.GetValueOrDefault(kind) + 1;
                jsonLines++;
                continue;
            }
            if (AppLogTextRules.TrySerilog(line, out _)) serilog++;
            if (AppLogTextRules.TryMelSimple(line, out _)) mel++;
            if (AppLogTextRules.TryPipe(line, out _)) pipe++;
            if (AppLogTextRules.TryGeneric(line, out _)) generic++;
        }
        int best = Math.Max(Math.Max(serilog, mel), Math.Max(pipe, generic));
        if (jsonLines > 0 && jsonLines >= best)
            return new[] { AppLogFormat.Clef, AppLogFormat.SerilogJson, AppLogFormat.MelJson, AppLogFormat.GenericJson }.MaxBy(kind => json.GetValueOrDefault(kind));
        if (best == 0) return AppLogFormat.Plain;
        foreach (var (format, count) in new[] { (AppLogFormat.SerilogText, serilog), (AppLogFormat.MelSimple, mel), (AppLogFormat.Pipe, pipe) })
            if (count > 0 && count * 10 >= best * 6) return format;
        return AppLogFormat.GenericText;
    }

    public static bool IsJson(AppLogFormat format) => format is AppLogFormat.Clef or AppLogFormat.SerilogJson or AppLogFormat.MelJson or AppLogFormat.GenericJson;

    /// <summary>The format as a person names it, for a status line.</summary>
    public static string Describe(AppLogFormat format) => format switch
    {
        AppLogFormat.Clef => "Serilog compact JSON",
        AppLogFormat.SerilogJson => "Serilog JSON",
        AppLogFormat.MelJson => "Microsoft.Extensions.Logging JSON",
        AppLogFormat.GenericJson => "JSON lines",
        AppLogFormat.SerilogText => "Serilog text",
        AppLogFormat.MelSimple => "Microsoft.Extensions.Logging console",
        AppLogFormat.Pipe => "NLog or log4net text",
        AppLogFormat.GenericText => "timestamped text",
        _ => "plain text",
    };
}

/// <summary>An entry of any format, read in full from its text.</summary>
public static class AppLogParser
{
    /// <summary>
    /// The entry whose text is <paramref name="text"/>: its lines, without line ends. A JSON format's line that is not JSON, and a
    /// text format's line that does not start an entry (text before the file's first entry), is read as plain text.
    /// </summary>
    public static AppLogEntry Parse(AppLogFormat format, string text, int index, int line, long offset, int length)
    {
        if (AppLogFormatDetector.IsJson(format))
            return AppLogJson.Parse(format, text, index, line, offset, length) ?? ParseText(AppLogFormat.Plain, text, index, line, offset, length);
        return ParseText(format, text, index, line, offset, length);
    }

    private static AppLogEntry ParseText(AppLogFormat format, string text, int index, int line, long offset, int length)
    {
        int firstEnd = text.IndexOf('\n');
        string first = firstEnd < 0 ? text : text[..firstEnd];
        if (!AppLogTextRules.TryHead(format, first, out var head)) head = AppLogTextRules.Plain(first);
        var message = new StringBuilder(first.Length).Append(first.AsSpan(Math.Min(head.MessageStart, first.Length)).TrimEnd());
        string? exception = null;
        if (firstEnd >= 0)
        {
            var rest = text[(firstEnd + 1)..].Split('\n');
            int start = Array.FindIndex(rest, part => AppLogTextRules.StartsException(part));
            int messageLines = start < 0 ? rest.Length : start;
            for (int at = 0; at < messageLines; at++)
            {
                // Microsoft's console indents the message by six spaces.
                var part = format == AppLogFormat.MelSimple ? Unindent(rest[at], 6) : rest[at].AsSpan();
                if (message.Length > 0 || part.Trim().Length > 0) (message.Length > 0 ? message.Append('\n') : message).Append(part.TrimEnd());
            }
            if (start >= 0)
            {
                var lines = rest[start..];
                if (format == AppLogFormat.MelSimple) for (int at = 0; at < lines.Length; at++) lines[at] = Unindent(lines[at], 6).ToString();
                exception = string.Join('\n', lines).TrimEnd();
            }
        }
        var properties = head.EventId is { } id ? new[] { new AppLogProperty("EventId", id) } : [];
        return new(index, line, offset, length, head.Time, head.HasOffset, head.Level ?? AppLogLevel.Information, head.Category, message.ToString().TrimEnd(), null,
            string.IsNullOrEmpty(exception) ? null : exception, properties, head.EventId, false, text);
    }

    private static ReadOnlySpan<char> Unindent(string line, int most)
    {
        int skip = 0;
        while (skip < most && skip < line.Length && line[skip] == ' ') skip++;
        return line.AsSpan(skip);
    }
}
