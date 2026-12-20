using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WpfStudio.Core.AppLogs;

/// <summary>
/// JSON lines as Serilog (compact and JsonFormatter), Microsoft.Extensions.Logging's JSON console and other libraries write them:
/// which of them a line is, its head for the index, and the whole entry.
/// </summary>
public static class AppLogJson
{
    /// <summary>The most properties an entry keeps, and the longest value; a property past either is cut and says so.</summary>
    public const int MaxProperties = 50, MaxPropertyValue = 2000;

    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = 64 };
    private static readonly JsonReaderOptions ReaderOptions = new() { MaxDepth = 64 };

    private static readonly string[] GenericTimes = ["time", "timestamp", "@timestamp", "ts", "date", "datetime", "@t"];
    private static readonly string[] GenericLevels = ["level", "severity", "lvl", "loglevel", "log.level", "levelname", "@l"];
    private static readonly string[] GenericMessages = ["message", "msg", "text", "@message", "@m", "body"];
    private static readonly string[] GenericCategories = ["logger", "category", "logger_name", "loggername", "sourcecontext", "source", "context"];
    private static readonly string[] GenericExceptions = ["exception", "error", "err", "stack", "stacktrace", "stack_trace", "exc_info", "@x"];

    /// <summary>Which JSON format a line is written in, from the names it uses; null when it is not a JSON object.</summary>
    public static AppLogFormat? Classify(ReadOnlySpan<byte> utf8)
    {
        utf8 = utf8.TrimStart(" \t"u8);
        if (utf8.IsEmpty || utf8[0] != (byte)'{') return null;
        bool clef = false, serilogTemplate = false, serilogLevel = false, melLevel = false, melCategory = false;
        try
        {
            var reader = new Utf8JsonReader(utf8, ReaderOptions);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.ValueSpan;
                if (name.SequenceEqual("@t"u8) || name.SequenceEqual("@mt"u8) || name.SequenceEqual("@m"u8)) clef = true;
                else if (name.SequenceEqual("MessageTemplate"u8) || name.SequenceEqual("RenderedMessage"u8)) serilogTemplate = true;
                else if (name.SequenceEqual("Level"u8)) serilogLevel = true;
                else if (name.SequenceEqual("LogLevel"u8)) melLevel = true;
                else if (name.SequenceEqual("Category"u8)) melCategory = true;
                reader.Read();
                reader.Skip();
            }
            if (reader.TokenType != JsonTokenType.EndObject) return null;
        }
        catch (JsonException)
        {
            return null;
        }
        return clef ? AppLogFormat.Clef : serilogTemplate && serilogLevel ? AppLogFormat.SerilogJson : melLevel && melCategory ? AppLogFormat.MelJson
            : serilogTemplate ? AppLogFormat.SerilogJson : AppLogFormat.GenericJson;
    }

    /// <summary>The time, level and category of a JSON line, read without building the rest; false when the line is not a JSON object.</summary>
    public static bool TryHead(AppLogFormat format, ReadOnlySpan<byte> utf8, out AppLogHead head)
    {
        head = default;
        utf8 = utf8.TrimStart(" \t"u8);
        if (utf8.IsEmpty || utf8[0] != (byte)'{') return false;
        DateTimeOffset? time = null;
        bool hasOffset = false;
        AppLogLevel? level = null;
        string? category = null;
        try
        {
            var reader = new Utf8JsonReader(utf8, ReaderOptions);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var role = RoleOf(format, reader.ValueSpan, reader.ValueIsEscaped);
                if (!reader.Read()) return false;
                switch (role)
                {
                    case Role.Time when time is null:
                        (time, hasOffset) = TimeOf(ref reader);
                        break;
                    case Role.Level when level is null:
                        level = LevelOf(ref reader);
                        break;
                    case Role.Category when category is null && reader.TokenType == JsonTokenType.String:
                        category = reader.GetString();
                        break;
                    case Role.Properties when reader.TokenType == JsonTokenType.StartObject:
                        // Serilog's JsonFormatter keeps SourceContext among the properties.
                        int depth = reader.CurrentDepth;
                        while (reader.Read() && !(reader.TokenType == JsonTokenType.EndObject && reader.CurrentDepth == depth))
                        {
                            if (reader.TokenType != JsonTokenType.PropertyName) continue;
                            bool source = reader.ValueSpan.SequenceEqual("SourceContext"u8);
                            reader.Read();
                            if (source && reader.TokenType == JsonTokenType.String) category ??= reader.GetString();
                            else reader.Skip();
                        }
                        continue;
                }
                reader.Skip();
            }
            if (reader.TokenType != JsonTokenType.EndObject) return false;
        }
        catch (JsonException)
        {
            return false;
        }
        // Serilog leaves out the level when it is Information.
        head = new(time, hasOffset, level ?? (format is AppLogFormat.Clef or AppLogFormat.SerilogJson ? AppLogLevel.Information : null), category, null, 0);
        return true;
    }

    /// <summary>The whole entry of a JSON line; null when the line is not a JSON object.</summary>
    public static AppLogEntry? Parse(AppLogFormat format, string line, int index, int lineNumber, long offset, int length)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line, DocumentOptions);
        }
        catch (JsonException)
        {
            return null;
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            DateTimeOffset? time = null;
            bool hasOffset = false;
            AppLogLevel? level = null;
            string? category = null, message = null, template = null, exception = null, eventId = null;
            var properties = new List<AppLogProperty>();
            int dropped = 0;
            void Add(string name, JsonElement value)
            {
                if (properties.Count >= MaxProperties)
                {
                    dropped++;
                    return;
                }
                properties.Add(new(name, Clip(Text(value))));
            }
            foreach (var property in root.EnumerateObject())
            {
                var value = property.Value;
                switch (RoleOf(format, property.Name))
                {
                    case Role.Time when time is null:
                        (time, hasOffset) = TimeOf(value);
                        break;
                    case Role.Level when level is null:
                        level = LevelOf(value);
                        break;
                    case Role.Category when category is null && value.ValueKind == JsonValueKind.String:
                        category = value.GetString();
                        break;
                    case Role.Message when message is null:
                        message = Text(value);
                        break;
                    case Role.Template when template is null:
                        template = Text(value);
                        break;
                    case Role.Exception when exception is null:
                        exception = Text(value);
                        break;
                    case Role.EventId when eventId is null:
                        eventId = EventIdOf(value);
                        break;
                    case Role.Properties when value.ValueKind == JsonValueKind.Object:
                        foreach (var inner in value.EnumerateObject())
                        {
                            if (inner.NameEquals("SourceContext") && inner.Value.ValueKind == JsonValueKind.String) category ??= inner.Value.GetString();
                            Add(inner.Name, inner.Value);
                        }
                        break;
                    case Role.State when value.ValueKind == JsonValueKind.Object:
                        // Microsoft's JSON console: the template is "{OriginalFormat}", the message is repeated as "Message".
                        foreach (var inner in value.EnumerateObject())
                        {
                            if (inner.NameEquals("{OriginalFormat}")) template ??= Text(inner.Value);
                            else if (!inner.NameEquals("Message")) Add(inner.Name, inner.Value);
                        }
                        break;
                    case Role.Scopes when value.ValueKind == JsonValueKind.Array:
                        int scope = 0;
                        foreach (var item in value.EnumerateArray())
                        {
                            if (item.ValueKind == JsonValueKind.Object)
                                foreach (var inner in item.EnumerateObject())
                                {
                                    if (!inner.NameEquals("Message") && !inner.NameEquals("{OriginalFormat}")) Add(inner.Name, inner.Value);
                                }
                            else Add($"Scope[{scope}]", item);
                            scope++;
                        }
                        break;
                    case Role.Ignored:
                        break;
                    default:
                        // Serilog's compact format escapes a property that starts with @ as @@.
                        Add(format == AppLogFormat.Clef && property.Name.StartsWith("@@", StringComparison.Ordinal) ? property.Name[1..] : property.Name, value);
                        break;
                }
            }
            if (dropped > 0) properties.Add(new("…", $"{dropped} more properties are not shown"));
            if (message is null && template is not null) message = AppLogTemplate.Render(template, name => Find(root, format, name));
            if (format is AppLogFormat.Clef or AppLogFormat.SerilogJson) level ??= AppLogLevel.Information;
            return new(index, lineNumber, offset, length, time, hasOffset, level ?? AppLogLevel.Information, category, message ?? "", template,
                string.IsNullOrEmpty(exception) ? null : exception, properties, eventId, true, line);
        }
    }

    /// <summary>A property's value for rendering a template: top level in the compact format, under Properties or State in the others.</summary>
    private static JsonElement? Find(JsonElement root, AppLogFormat format, string name)
    {
        if (format == AppLogFormat.Clef) return root.TryGetProperty(name, out var value) ? value : null;
        foreach (string container in new[] { "Properties", "State" })
            if (root.TryGetProperty(container, out var properties) && properties.ValueKind == JsonValueKind.Object && properties.TryGetProperty(name, out var value)) return value;
        return root.TryGetProperty(name, out var top) ? top : null;
    }

    private enum Role { Other, Time, Level, Category, Message, Template, Exception, EventId, Properties, State, Scopes, Ignored }

    private static Role RoleOf(AppLogFormat format, string name)
    {
        Span<byte> utf8 = stackalloc byte[Math.Min(Encoding.UTF8.GetMaxByteCount(name.Length), 256)];
        return Encoding.UTF8.TryGetBytes(name, utf8, out int written) ? RoleOf(format, utf8[..written], escaped: false) : Role.Other;
    }

    private static Role RoleOf(AppLogFormat format, ReadOnlySpan<byte> name, bool escaped)
    {
        if (escaped) return Role.Other;
        switch (format)
        {
            case AppLogFormat.Clef:
                return name.SequenceEqual("@t"u8) ? Role.Time : name.SequenceEqual("@l"u8) ? Role.Level : name.SequenceEqual("@m"u8) ? Role.Message
                    : name.SequenceEqual("@mt"u8) ? Role.Template : name.SequenceEqual("@x"u8) ? Role.Exception : name.SequenceEqual("@i"u8) ? Role.EventId
                    : name.SequenceEqual("SourceContext"u8) ? Role.Category : name.SequenceEqual("@r"u8) || name.SequenceEqual("@tr"u8) || name.SequenceEqual("@sp"u8) ? Role.Ignored : Role.Other;
            case AppLogFormat.SerilogJson:
                return name.SequenceEqual("Timestamp"u8) ? Role.Time : name.SequenceEqual("Level"u8) ? Role.Level : name.SequenceEqual("RenderedMessage"u8) ? Role.Message
                    : name.SequenceEqual("MessageTemplate"u8) ? Role.Template : name.SequenceEqual("Exception"u8) ? Role.Exception : name.SequenceEqual("Properties"u8) ? Role.Properties
                    : name.SequenceEqual("Renderings"u8) ? Role.Ignored : Role.Other;
            case AppLogFormat.MelJson:
                return name.SequenceEqual("Timestamp"u8) ? Role.Time : name.SequenceEqual("LogLevel"u8) ? Role.Level : name.SequenceEqual("Category"u8) ? Role.Category
                    : name.SequenceEqual("Message"u8) ? Role.Message : name.SequenceEqual("Exception"u8) ? Role.Exception : name.SequenceEqual("EventId"u8) ? Role.EventId
                    : name.SequenceEqual("State"u8) ? Role.State : name.SequenceEqual("Scopes"u8) ? Role.Scopes : Role.Other;
            default:
                return IsAny(name, GenericTimes) ? Role.Time : IsAny(name, GenericLevels) ? Role.Level : IsAny(name, GenericMessages) ? Role.Message
                    : IsAny(name, GenericCategories) ? Role.Category : IsAny(name, GenericExceptions) ? Role.Exception : Role.Other;
        }
    }

    /// <summary>ASCII names compared without case, so "Level", "level" and "LEVEL" all count.</summary>
    private static bool IsAny(ReadOnlySpan<byte> name, string[] candidates)
    {
        foreach (string candidate in candidates)
        {
            if (candidate.Length != name.Length) continue;
            bool same = true;
            for (int index = 0; index < name.Length && same; index++) same = (char)(name[index] | 0x20) == candidate[index] || name[index] == candidate[index];
            if (same) return true;
        }
        return false;
    }

    private static (DateTimeOffset?, bool) TimeOf(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out double number)) return (FromEpoch(number), true);
        if (reader.TokenType != JsonTokenType.String || reader.ValueIsEscaped || reader.ValueSpan.Length > 64) return (null, false);
        Span<char> text = stackalloc char[64];
        int count = Encoding.UTF8.GetChars(reader.ValueSpan, text);
        return TimeOf(text[..count]);
    }

    private static (DateTimeOffset?, bool) TimeOf(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) ? (FromEpoch(number), true)
        : value.ValueKind == JsonValueKind.String ? TimeOf(value.GetString().AsSpan()) : (null, false);

    /// <summary>An ISO 8601 time, with a space or a T; without a zone it is this machine's time.</summary>
    public static (DateTimeOffset? Time, bool HasOffset) TimeOf(ReadOnlySpan<char> text)
    {
        text = text.Trim();
        if (AppLogTextRules.TryTimestamp(text, out var time, out bool hasOffset, out int length) && length == text.Length) return (time, hasOffset);
        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AllowWhiteSpaces, out time)) return (null, false);
        bool zone = text.EndsWith("Z", StringComparison.OrdinalIgnoreCase) || text.Length > 10 && text[10..].IndexOfAny('+', '-') >= 0;
        return (time, zone);
    }

    /// <summary>Seconds or milliseconds since 1970, as pino and others write them.</summary>
    private static DateTimeOffset? FromEpoch(double number)
    {
        try
        {
            return number switch
            {
                > 1e14 => null,
                > 1e11 => DateTimeOffset.FromUnixTimeMilliseconds((long)number),
                > 1e8 => DateTimeOffset.FromUnixTimeMilliseconds((long)(number * 1000)),
                _ => null,
            };
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static AppLogLevel? LevelOf(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int number)) return FromNumber(number);
        if (reader.TokenType != JsonTokenType.String || reader.ValueSpan.Length > 16) return null;
        Span<char> text = stackalloc char[16];
        int count = Encoding.UTF8.GetChars(reader.ValueSpan, text);
        return AppLogLevels.Parse(text[..count]);
    }

    private static AppLogLevel? LevelOf(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? FromNumber(number)
        : value.ValueKind == JsonValueKind.String ? AppLogLevels.Parse(value.GetString()) : null;

    /// <summary>Microsoft's LogLevel numbers (0 Trace … 5 Critical), or pino's (10 trace … 60 fatal).</summary>
    private static AppLogLevel FromNumber(int number) => number switch
    {
        <= 5 and >= 0 => (AppLogLevel)number,
        <= 10 => AppLogLevel.Trace,
        <= 20 => AppLogLevel.Debug,
        <= 30 => AppLogLevel.Information,
        <= 40 => AppLogLevel.Warning,
        <= 50 => AppLogLevel.Error,
        _ => AppLogLevel.Fatal,
    };

    private static string? EventIdOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => value.TryGetProperty("Id", out var id) ? Text(id) + (value.TryGetProperty("Name", out var name) && name.ValueKind == JsonValueKind.String ? " " + name.GetString() : "") : Text(value),
        JsonValueKind.Null => null,
        _ => Text(value),
    };

    /// <summary>A value as text: strings as they are, everything else as its JSON.</summary>
    public static string Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.Null => "null",
        _ => value.GetRawText(),
    };

    private static string Clip(string value) => value.Length <= MaxPropertyValue ? value : string.Concat(value.AsSpan(0, MaxPropertyValue), $"… ({value.Length - MaxPropertyValue:N0} more characters)");
}
