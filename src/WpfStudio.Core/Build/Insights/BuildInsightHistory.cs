using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Build.Insights;

/// <summary>
/// The last <see cref="Limit"/> timed builds of a workspace, newest first, in one small file per workspace under the
/// IDE's data folder. A file that cannot be read is treated as empty: the history is a convenience, never a reason for a
/// timed build to fail.
/// </summary>
public sealed class BuildInsightHistory(string directory)
{
    public const int Limit = 20;
    /// <summary>
    /// Targets and tasks kept per stored run: the slowest ones, with the time under which the rest were dropped. A
    /// comparison cuts both runs to this many, so a report compares the same right after its build and from history.
    /// </summary>
    public const int StoredTimings = 60;
    /// <summary>1: runs say where their lists were cut. Files without a version were written before that.</summary>
    private const int FormatVersion = 1;

    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() }, WriteIndented = false };

    private sealed record Stored(string Workspace, IReadOnlyList<BuildInsightReport> Runs, int Version = 0);

    /// <summary>The file of <paramref name="workspace"/>: named by a hash of its full path, so any path makes a valid file name.</summary>
    public string FileFor(string workspace)
    {
        var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(workspace).ToUpperInvariant())))[..16];
        return Path.Combine(directory, key + ".json");
    }

    public async Task<IReadOnlyList<BuildInsightReport>> LoadAsync(string workspace, CancellationToken cancellationToken = default)
    {
        var file = FileFor(workspace);
        try
        {
            if (!File.Exists(file)) return [];
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
            var stored = await JsonSerializer.DeserializeAsync<Stored>(stream, Json, cancellationToken).ConfigureAwait(false);
            return stored is { Runs: { } runs } && string.Equals(stored.Workspace, Path.GetFullPath(workspace), StringComparison.OrdinalIgnoreCase)
                ? [.. runs.Where(run => run is { Projects: not null, Targets: not null, Tasks: not null }).Take(Limit).Select(run => stored.Version < FormatVersion ? Unmarked(run) : run)] : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>Puts <paramref name="report"/> first and keeps the newest <see cref="Limit"/>; returns the runs as now stored.</summary>
    public async Task<IReadOnlyList<BuildInsightReport>> AddAsync(BuildInsightReport report, CancellationToken cancellationToken = default)
    {
        var workspace = Path.GetFullPath(report.Workspace);
        var runs = (IReadOnlyList<BuildInsightReport>)[Trim(report), .. (await LoadAsync(workspace, cancellationToken).ConfigureAwait(false)).Take(Limit - 1)];
        Directory.CreateDirectory(directory);
        await AtomicFile.WriteAsync(FileFor(workspace), JsonSerializer.SerializeToUtf8Bytes(new Stored(workspace, runs, FormatVersion), Json), cancellationToken).ConfigureAwait(false);
        return runs;
    }

    /// <summary>
    /// The newest run with timings before <paramref name="current"/> with the same scope, the same loaded projects
    /// (<see cref="BuildInsightReport.ScopeKey"/>), configuration and operation, from runs listed newest first. A cancelled
    /// run measured too little to compare with, and a run without a key may have loaded other projects.
    /// </summary>
    public static BuildInsightReport? PreviousOf(IReadOnlyList<BuildInsightReport> runs, BuildInsightReport current) =>
        current.ScopeKey is null ? null :
        runs.FirstOrDefault(run => run.HasTimings && run.StartedAt < current.StartedAt && run.Scope == current.Scope
            && string.Equals(run.ScopeKey, current.ScopeKey, StringComparison.Ordinal)
            && string.Equals(run.Configuration, current.Configuration, StringComparison.OrdinalIgnoreCase) && run.Operation == current.Operation);

    private static BuildInsightReport Trim(BuildInsightReport report)
    {
        var (targets, targetsCut) = BuildInsightTimings.Keep(report.Targets, StoredTimings, report.TargetsCutAt);
        var (tasks, tasksCut) = BuildInsightTimings.Keep(report.Tasks, StoredTimings, report.TasksCutAt);
        return report with { Targets = targets, TargetsCutAt = targetsCut, Tasks = tasks, TasksCutAt = tasksCut };
    }

    /// <summary>
    /// A run stored before cuts were recorded: a full list of <see cref="StoredTimings"/> may have been cut there, and
    /// anything dropped took at most its last (fastest) entry's time.
    /// </summary>
    private static BuildInsightReport Unmarked(BuildInsightReport run) => run with
    {
        TargetsCutAt = run.TargetsCutAt ?? (run.Targets.Count >= StoredTimings ? run.Targets.Min(timing => timing.Time) : null),
        TasksCutAt = run.TasksCutAt ?? (run.Tasks.Count >= StoredTimings ? run.Tasks.Min(timing => timing.Time) : null),
    };
}
