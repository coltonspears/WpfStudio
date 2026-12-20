using System.Globalization;

namespace WpfStudio.Core.Projects.Publish;

/// <summary>What a publish left in its folder: how many files, their size, the five largest and the program to run.</summary>
public sealed record PublishSummary(int FileCount, long TotalBytes, IReadOnlyList<PublishFileInfo> Largest, string? Executable)
{
    public static PublishSummary Of(IReadOnlyList<PublishFileInfo> files, string assemblyName)
    {
        var largest = files.OrderByDescending(file => file.Length).ThenBy(file => file.RelativePath, StringComparer.OrdinalIgnoreCase).Take(5).ToArray();
        // The program is the assembly's own .exe at the top of the folder; portable output has only the .dll to run with dotnet.
        var top = files.Where(file => !file.RelativePath.Contains(Path.DirectorySeparatorChar) && !file.RelativePath.Contains(Path.AltDirectorySeparatorChar)).ToArray();
        var executable = top.FirstOrDefault(file => file.RelativePath.Equals(assemblyName + ".exe", StringComparison.OrdinalIgnoreCase))
            ?? (top.Where(file => file.RelativePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).ToArray() is [var only] ? only : null)
            ?? top.FirstOrDefault(file => file.RelativePath.Equals(assemblyName + ".dll", StringComparison.OrdinalIgnoreCase));
        return new(files.Count, files.Sum(file => file.Length), largest, executable?.RelativePath);
    }

    /// <summary>A size as people read it: 950 bytes, 12.4 KB, 98.1 MB, 1.2 GB (1 KB is 1,024 bytes, as Explorer counts).</summary>
    public static string FormatSize(long bytes)
    {
        var culture = CultureInfo.InvariantCulture;
        if (bytes < 1024) return bytes.ToString("N0", culture) + (bytes == 1 ? " byte" : " bytes");
        string[] units = ["KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = -1;
        do
        {
            value /= 1024;
            unit++;
        } while (value >= 1024 && unit < units.Length - 1);
        return value.ToString(value >= 100 ? "N0" : "N1", culture) + " " + units[unit];
    }

    public string Describe() => $"{FileCount:N0} {(FileCount == 1 ? "file" : "files")}, {FormatSize(TotalBytes)}";
}

/// <summary>
/// One earlier publish, kept per workspace: where it went, how large it was, and the files it wrote there. The files are what
/// "Delete existing files first" may delete later; nothing else in the folder is ever deleted.
/// </summary>
public sealed record PublishHistoryRecord(string Key, string Folder, DateTimeOffset When, int FileCount, long TotalBytes, List<string> Files)
{
    /// <summary>More than a publish writes; a larger folder keeps no list, so nothing in it is deleted later.</summary>
    public const int MaxFiles = 20_000;

    /// <summary>The same profile of the same project; publishing without a profile counts as one more profile.</summary>
    public static string KeyOf(string projectPath, string? profileName) => Path.GetFullPath(projectPath).ToUpperInvariant() + "|" + (profileName ?? "").ToUpperInvariant();

    public static PublishHistoryRecord Create(string key, string folder, DateTimeOffset when, IReadOnlyList<PublishFileInfo> files) =>
        new(key, PublishPaths.Trim(folder), when, files.Count, files.Sum(file => file.Length), files.Count <= MaxFiles ? [.. files.Select(file => file.RelativePath)] : []);

    /// <summary>The records with this one in place of any earlier one for its key, newest first, at most <paramref name="keep"/>.</summary>
    public static IReadOnlyList<PublishHistoryRecord> With(IReadOnlyList<PublishHistoryRecord> records, PublishHistoryRecord record, int keep = 50) =>
        [.. records.Where(other => !string.Equals(other.Key, record.Key, StringComparison.Ordinal)).Prepend(record).Take(keep)];

    /// <summary>Every file earlier publishes from here wrote to <paramref name="folder"/>.</summary>
    public static IReadOnlyCollection<string> WrittenTo(IEnumerable<PublishHistoryRecord> records, string folder) =>
        records.Where(record => PublishPaths.Same(record.Folder, folder)).SelectMany(record => record.Files).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>"Last time 152.3 MB in 410 files (Dec 16); now 98.1 MB in 3 files: 54.2 MB smaller." Null without an earlier publish.</summary>
    public static string? Compare(PublishHistoryRecord? previous, PublishSummary now)
    {
        if (previous is null) return null;
        var culture = CultureInfo.InvariantCulture;
        var then = $"Last time {PublishSummary.FormatSize(previous.TotalBytes)} in {previous.FileCount:N0} {(previous.FileCount == 1 ? "file" : "files")} ({previous.When.ToLocalTime().ToString("MMM d", culture)})";
        var difference = now.TotalBytes - previous.TotalBytes;
        var change = difference == 0 ? "the same size" : PublishSummary.FormatSize(Math.Abs(difference)) + (difference > 0 ? " larger" : " smaller");
        return $"{then}; now {PublishSummary.FormatSize(now.TotalBytes)} in {now.FileCount:N0} {(now.FileCount == 1 ? "file" : "files")}: {change}.";
    }
}
