namespace WpfStudio.Core.History;

/// <summary>
/// Which files never get a local history. History is a second copy of source text outside the repository, so files
/// that usually hold secrets are left out, as are build output and other tools' own folders.
/// </summary>
public static class LocalHistoryRules
{
    private static readonly HashSet<string> ExcludedFolders = new(StringComparer.OrdinalIgnoreCase) { ".git", "bin", "obj", ".vs", "node_modules" };
    private static readonly HashSet<string> ExcludedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".pfx", ".p12", ".snk", ".key", ".pem", ".user" };

    /// <summary>The rules as shown to the user, where the overlay says what is not kept.</summary>
    public const string Summary = "Not kept: *.pfx, *.p12, *.snk, *.key, *.pem, .env*, secrets.json, *.user, files over 2 MB, binary files, and anything under .git, bin, obj, .vs or node_modules.";

    /// <summary>True for a workspace-relative path whose versions must not be kept.</summary>
    public static bool IsExcluded(string relativePath)
    {
        var segments = relativePath.Split('/', '\\');
        for (var i = 0; i < segments.Length - 1; i++)
            if (ExcludedFolders.Contains(segments[i])) return true;
        var name = segments[^1];
        return name.Length == 0 || name.StartsWith(".env", StringComparison.OrdinalIgnoreCase) || name.Equals("secrets.json", StringComparison.OrdinalIgnoreCase)
            || ExcludedExtensions.Contains(Path.GetExtension(name));
    }

    /// <summary>Text with a NUL character came from a binary file read as text; its versions would be unreadable as a diff.</summary>
    public static bool IsBinary(string text) => text.Contains('\0');
}

/// <summary>How kept versions are described in the local history views, worked out here so it can be tested without a window.</summary>
public static class LocalHistoryText
{
    /// <summary>"10:42 · 3 min ago": the clock time in the local zone and how long ago that was.</summary>
    public static string When(DateTimeOffset time, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        var local = TimeZoneInfo.ConvertTime(time, zone ?? TimeZoneInfo.Local);
        return local.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) + " · " + Ago(now - time);
    }

    /// <summary>"just now", "3 min ago", "2 h ago", "4 days ago".</summary>
    public static string Ago(TimeSpan elapsed) => elapsed.TotalMinutes switch
    {
        < 1 => "just now",
        < 60 => $"{(int)elapsed.TotalMinutes} min ago",
        < 60 * 24 => $"{(int)elapsed.TotalHours} h ago",
        _ => (int)elapsed.TotalDays == 1 ? "1 day ago" : $"{(int)elapsed.TotalDays} days ago",
    };

    /// <summary>The heading of the day a version belongs to: "Today", "Yesterday", or "Monday 14 December".</summary>
    public static string Day(DateTimeOffset time, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var day = TimeZoneInfo.ConvertTime(time, zone).Date;
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        if (day == today) return "Today";
        if (day == today.AddDays(-1)) return "Yesterday";
        var format = day.Year == today.Year ? "dddd d MMMM" : "dddd d MMMM yyyy";
        return day.ToString(format, System.Globalization.CultureInfo.CurrentCulture);
    }

    /// <summary>What a reason means to the user, as the list shows it.</summary>
    public static string Reason(LocalHistoryReason reason) => reason switch
    {
        LocalHistoryReason.Opened => "Opened",
        LocalHistoryReason.Saved => "Saved",
        LocalHistoryReason.BeforeExternalChange => "Before a change outside WpfStudio",
        LocalHistoryReason.Reloaded => "Loaded from disk",
        LocalHistoryReason.BeforeRefactor => "Before a rename or refactoring",
        LocalHistoryReason.BeforeRestore => "Before a restore",
        LocalHistoryReason.BeforeDiscard => "Unsaved edits that were discarded",
        LocalHistoryReason.Deleted => "Deleted",
        LocalHistoryReason.Label => "Unsaved, at a label",
        LocalHistoryReason.ChangedOnDisk => "Changed outside WpfStudio",
        _ => reason.ToString(),
    };

    /// <summary>The question asked before a shorter retention period removes versions; null when it removes none.</summary>
    public static string? ShorterRetentionQuestion(int days, LocalHistoryPruneForecast forecast)
    {
        if (forecast.Versions == 0) return null;
        static string Count(int count, string one) => count == 1 ? $"1 {one}" : $"{count} {one}s";
        var deleted = forecast.DeletedFiles == 0 ? ""
            : $", including the only kept {(forecast.DeletedFiles == 1 ? "copy" : "copies")} of {Count(forecast.DeletedFiles, "deleted file")}";
        return $"Keeping history for {days} days removes {Count(forecast.Versions, "version")} of {Count(forecast.Files, "file")} now{deleted}. This cannot be undone.";
    }

    /// <summary>"+3 −1", or empty for a file's first version and for a version that changed no lines.</summary>
    public static string Lines(int? added, int? removed) =>
        (added ?? 0) + (removed ?? 0) == 0 ? "" : ((added > 0 ? $"+{added}" : "") + (removed > 0 ? (added > 0 ? " " : "") + $"−{removed}" : ""));

    /// <summary>
    /// The workspace view's filter: <paramref name="query"/> matches anywhere in the path or label, case ignored;
    /// <paramref name="since"/> keeps only versions kept after that moment (a label's time); the unsaved text kept with
    /// a label is kept just before it, so it is not "changed since".
    /// </summary>
    public static bool Matches(LocalHistoryEntry entry, string? query, DateTimeOffset? since) =>
        (since is null || entry.Time > since)
        && (string.IsNullOrWhiteSpace(query) || entry.Path.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)
            || entry.Label?.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase) == true);
}
