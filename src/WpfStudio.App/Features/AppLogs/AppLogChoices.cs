using System.Globalization;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.AppLogs;

namespace WpfStudio.App.Features.AppLogs;

/// <summary>A project whose logs can be shown: its name and where its build and data folders are.</summary>
public sealed record AppLogProjectChoice(string Name, AppLogProjectInfo Info);

/// <summary>A log file or rolling set the list offers, or a file the user chose with Browse… or from the editor.</summary>
/// <param name="Set">The set the search found; null for a file chosen by hand.</param>
/// <param name="Path">The chosen file; null for a found set, whose newest file opens.</param>
public sealed record AppLogFileChoice(string Name, string Folder, string Origin, AppLogSet? Set, string? Path, bool IsRecent, string Detail)
{
    /// <summary>The file this choice opens first: the set's newest, or the one chosen.</summary>
    public string FirstPath => Path ?? Set!.Newest.Path;
    public string ToolTip => $"{System.IO.Path.Combine(Folder, Name)}\nFound in {Origin}" + (Set is { IsRolling: true } set ? $"\n{set.Files.Count} files, newest first" : "");

    public static AppLogFileChoice Found(AppLogSet set, DateTimeOffset? runStarted) =>
        new(set.Name, set.Folder, set.Origin, set, null, runStarted is { } started && set.Newest.LastWrite >= started,
            AppLogText.Size(set.Size) + " · " + AppLogText.When(set.Newest.LastWrite) + (set.IsRolling ? $" · {set.Files.Count} files" : ""));

    public static AppLogFileChoice Chosen(string path, string origin)
    {
        var info = new FileInfo(path);
        return new(info.Name, info.DirectoryName ?? "", origin, null, info.FullName, false,
            info.Exists ? AppLogText.Size(info.Length) + " · " + AppLogText.When(info.LastWriteTimeUtc) : "not found");
    }
}

/// <summary>One file of a rolling set, for the list of its older files.</summary>
public sealed record AppLogSetFileChoice(string Path, string Label);

/// <summary>A level chip: shown or hidden, and how many entries of that level the other filters keep.</summary>
public sealed partial class AppLogLevelChip(AppLogLevel level, Action changed) : ObservableObject
{
    public AppLogLevel Level { get; } = level;
    public string Name { get; } = level switch { AppLogLevel.Information => "Info", _ => level.ToString() };

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial int Count { get; set; }

    public string Label => $"{Name} {Count:N0}";
    partial void OnIsCheckedChanged(bool value) => changed();
}

/// <summary>A category of the file, with how many entries it has; the empty name stands for every category.</summary>
public sealed partial class AppLogCategoryChoice(string name) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial int Count { get; set; }

    public string Label => (Name.Length == 0 ? "All categories" : Name) + $" ({Count:N0})";
}

public enum AppLogTimeRange { All, ThisRun, LastFiveMinutes, LastHour, Custom }

public sealed record AppLogTimeRangeChoice(AppLogTimeRange Range, string Label);

/// <summary>A day of the file's entries, for a custom range.</summary>
public sealed record AppLogDayChoice(DateOnly Day, string Label);

/// <summary>A message that repeats: its template or masked text, how often, its highest level, and when it was first and last written.</summary>
public sealed class AppLogGroupViewModel(AppLogGroup group)
{
    public string Key { get; } = group.Key;
    public AppLogLevel Level { get; } = group.Level;
    public string LevelText { get; } = AppLogLevels.Short(group.Level);
    public int Count { get; } = group.Count;
    public string CountText { get; } = group.Count.ToString("N0", CultureInfo.CurrentCulture);

    public string When { get; } = group.First is { } first && group.Last is { } last
        ? (first == last ? AppLogText.Stamp(first) : $"{AppLogText.Stamp(first)} – {AppLogText.Stamp(last)}") : "";

    public bool IsOther => Key == AppLogSearch.OtherGroupKey;
}

/// <summary>A line of an exception: a stack frame, with its file and line when the build left them, or any other line as text.</summary>
public sealed class AppLogFrameViewModel(AppLogStackLine line)
{
    public string Text { get; } = line.Text.Trim();
    public string? File { get; } = line.File;
    public int Line { get; } = line.Line ?? 1;
    public bool HasSource { get; } = line.HasSource;
    public bool IsFrame { get; } = line.IsFrame;
    public string Location { get; } = line.HasSource ? $"{Path.GetFileName(line.File)}:{line.Line}" : "";
}

public sealed record AppLogPropertyRow(string Name, string Value);

/// <summary>The selected entry in full: its message, template, properties and exception, with the frames that have source as links.</summary>
public sealed class AppLogDetailsViewModel
{
    public AppLogDetailsViewModel(AppLogEntry entry)
    {
        Entry = entry;
        Heading = $"{AppLogLevels.Name(entry.Level)} · " + (entry.Time is { } time ? time.ToString(entry.TimeHasOffset ? "yyyy-MM-dd HH:mm:ss.fff zzz" : "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) : "no time")
            + $" · line {entry.Line:N0}";
        Properties = [.. entry.Properties.Select(property => new AppLogPropertyRow(property.Name, property.Value))];
        Frames = entry.Exception is { } exception ? [.. AppLogStackTrace.Parse(exception).Select(line => new AppLogFrameViewModel(line))] : [];
    }

    public AppLogEntry Entry { get; }
    public string Heading { get; }
    public string Category => Entry.Category ?? "";
    public string Message => Entry.Message;
    /// <summary>The template, when it says more than the message: a JSON log's, with its holes.</summary>
    public string? Template => Entry.Template is { } template && template != Entry.Message ? template : null;
    public string? EventId => Entry.EventId;
    public IReadOnlyList<AppLogPropertyRow> Properties { get; }
    public IReadOnlyList<AppLogFrameViewModel> Frames { get; }
    public bool HasProperties => Properties.Count > 0;
    public bool HasException => Frames.Count > 0;
    public bool IsJson => Entry.IsJson;

    /// <summary>The JSON line indented, or as written when it does not parse.</summary>
    public string Json()
    {
        try
        {
            using var document = JsonDocument.Parse(Entry.Raw);
            return JsonSerializer.Serialize(document.RootElement, Indented);
        }
        catch (JsonException)
        {
            return Entry.Raw;
        }
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}

/// <summary>Short texts for sizes and times, as the file list shows them.</summary>
public static class AppLogText
{
    public static string Size(long bytes) => bytes switch
    {
        >= 1024 * 1024 => (bytes / (1024d * 1024)).ToString("0.0", CultureInfo.CurrentCulture) + " MB",
        >= 1024 => (bytes / 1024d).ToString("0", CultureInfo.CurrentCulture) + " KB",
        _ => bytes.ToString(CultureInfo.CurrentCulture) + " bytes",
    };

    /// <summary>"today 10:42", "yesterday 18:03" or "2024-12-17 18:03", in local time.</summary>
    public static string When(DateTimeOffset time, DateTimeOffset? now = null)
    {
        var local = time.ToLocalTime();
        var today = DateOnly.FromDateTime((now ?? DateTimeOffset.Now).ToLocalTime().DateTime);
        var day = DateOnly.FromDateTime(local.DateTime);
        string clock = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return day == today ? "today " + clock : day == today.AddDays(-1) ? "yesterday " + clock : local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    public static string Stamp(DateTimeOffset time) => time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>"1 entry", "12,345 entries".</summary>
    public static string Count(int count, string one, string many) => count == 1 ? "1 " + one : count.ToString("N0", CultureInfo.CurrentCulture) + " " + many;
}

/// <summary>
/// The file of the solution a stack frame means when the path it names is not on this machine, such as a path on the build server:
/// a file of the same name whose folders match the most of the frame's folders, counted from the file up.
/// </summary>
public static class AppLogSourceMatch
{
    public static string? Find(string framePath, IEnumerable<string> solutionFiles)
    {
        string name = FileName(framePath);
        if (name.Length == 0) return null;
        var wanted = Parts(framePath);
        string? best = null;
        int bestScore = -1;
        foreach (string candidate in solutionFiles)
        {
            if (!string.Equals(FileName(candidate), name, StringComparison.OrdinalIgnoreCase)) continue;
            var parts = Parts(candidate);
            int score = 0;
            while (score < wanted.Length && score < parts.Length && string.Equals(wanted[^(score + 1)], parts[^(score + 1)], StringComparison.OrdinalIgnoreCase)) score++;
            if (score > bestScore)
            {
                best = candidate;
                bestScore = score;
            }
        }
        return best;
    }

    /// <summary>Windows and Unix separators both, whichever machine wrote the path.</summary>
    private static string[] Parts(string path) => path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
    private static string FileName(string path) => Parts(path) is { Length: > 0 } parts ? parts[^1] : "";
}
