using System.Globalization;

namespace WpfStudio.Core.Inputs;

/// <summary>An event source the profiler can record beside what it always records, with the keywords and level that make it useful.</summary>
public sealed record EventProviderChoice(string Name, string Description, string Keywords = "", int Level = 4);

/// <summary>A level of <c>Name:Keywords:Level</c>, by number as the profiler reads it and by name as people know it.</summary>
public sealed record EventLevelChoice(int Value, string Label);

/// <summary>
/// The profiler's "More providers" text, <c>Name[:Keywords[:Level[:arguments]]]</c> entries separated by commas, seen as
/// a checklist of well-known providers. The text stays what is recorded: checking a provider adds its entry, unchecking
/// removes it, a level rewrites only the level, and everything else in the text, such as custom providers, is kept.
/// </summary>
public static class EventProviderChoices
{
    // The separators the profiler splits the text on (PerformanceProfilerViewModel.Options).
    private static readonly char[] Separators = [',', ' ', ';', '\n', '\r'];

    /// <summary>
    /// Providers worth recording in a desktop application. The runtime, its counters and activities are left out:
    /// every recording has them already, and listing one again is refused.
    /// </summary>
    public static IReadOnlyList<EventProviderChoice> WellKnown { get; } =
    [
        new("Microsoft-Extensions-Logging", "ILogger messages, formatted", "0x4", 4),
        new("System.Net.Http", "HTTP requests: start, stop, failures and connections", "", 4),
        new("System.Net.NameResolution", "DNS lookups and how long they took", "", 4),
        new("System.Net.Sockets", "Socket connects and their failures", "", 4),
        new("System.Net.Security", "TLS handshakes", "", 4),
        new("Microsoft.Data.SqlClient.EventSource", "SQL commands run through Microsoft.Data.SqlClient", "0x1", 4),
        new("System.Data.SqlClient.EventSource", "SQL commands run through System.Data.SqlClient", "", 4),
        new("Microsoft.AspNetCore.Hosting", "ASP.NET Core requests, for an app that hosts a web server", "", 4),
    ];

    public static IReadOnlyList<EventLevelChoice> Levels { get; } =
    [
        new(1, "Critical"), new(2, "Errors"), new(3, "Warnings"), new(4, "Information"), new(5, "Everything (verbose)")
    ];

    /// <summary>The entries of the text, as the profiler splits them.</summary>
    public static IReadOnlyList<string> Entries(string? text) =>
        string.IsNullOrWhiteSpace(text) ? [] : text.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The entry for the provider named <paramref name="name"/>, ignoring case as the profiler does; null when it is not listed.</summary>
    public static string? Find(string? text, string name) => Entries(text).FirstOrDefault(entry => NameOf(entry).Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The level an entry asks for, or null when it names none (the profiler then records everything) or one it does not know.</summary>
    public static int? LevelOf(string entry)
    {
        string[] parts = entry.Split(':', 4);
        if (parts.Length < 3 || parts[2].Trim() is not { Length: > 0 } level) return null;
        if (int.TryParse(level, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)) return number is >= 0 and <= 5 ? number : null;
        return level.ToUpperInvariant() switch
        {
            "LOGALWAYS" => 0, "CRITICAL" => 1, "ERROR" => 2, "WARNING" => 3, "INFORMATIONAL" => 4, "VERBOSE" => 5, _ => null
        };
    }

    /// <summary>The entry a checked provider adds.</summary>
    public static string Entry(EventProviderChoice choice, int level) => $"{choice.Name}:{choice.Keywords}:{level.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The entry with its level replaced; its keywords and arguments stay as they were.</summary>
    public static string WithLevel(string entry, int level)
    {
        string[] parts = entry.Split(':', 4);
        string keywords = parts.Length > 1 ? parts[1] : "";
        string rest = parts.Length > 3 ? ":" + parts[3] : "";
        return $"{parts[0]}:{keywords}:{level.ToString(CultureInfo.InvariantCulture)}{rest}";
    }

    /// <summary>
    /// The text with the entry for <paramref name="name"/> replaced by <paramref name="entry"/>, added at the end when the
    /// provider was not listed, or removed when <paramref name="entry"/> is null. The other entries keep their order.
    /// </summary>
    public static string Set(string? text, string name, string? entry)
    {
        var entries = Entries(text).ToList();
        int index = entries.FindIndex(existing => NameOf(existing).Equals(name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            entries.RemoveAll(existing => NameOf(existing).Equals(name, StringComparison.OrdinalIgnoreCase));
            if (entry is not null) entries.Insert(Math.Min(index, entries.Count), entry);
        }
        else if (entry is not null) entries.Add(entry);
        return string.Join(", ", entries);
    }

    private static string NameOf(string entry) => entry.Split(':', 2)[0].Trim();
}
