using System.Globalization;
using System.Text.Json;
using WpfStudio.Api.Models;
using WpfStudio.Core.History;
using WpfStudio.Core.IO;

namespace WpfStudio.Api.Load;

/// <summary>A finished load run as the history keeps it: what ran, how hard, and its totals. No per-second series and no responses.</summary>
public sealed class ApiLoadRecord
{
    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public string Id { get; set; } = ApiRequest.NewId();
    public DateTimeOffset StartedAt { get; set; }
    public string Collection { get; set; } = "";
    public string CollectionId { get; set; } = "";
    /// <summary>The request's id, or null when every request ran in order.</summary>
    public string? RequestId { get; set; }
    public string Target { get; set; } = "";
    public string Environment { get; set; } = "";
    public string EnvironmentId { get; set; } = "";
    public ApiLoadPlan Plan { get; set; } = new();
    public double Seconds { get; set; }
    public long Completed { get; set; }
    public long Errors { get; set; }
    /// <summary>Responses that arrived in full, whose times the percentiles are of. Null in runs kept before it was recorded.</summary>
    public long? Timed { get; set; }
    /// <summary>Responses whose body tests could not be judged; 0 in runs kept before it was recorded.</summary>
    public long Unchecked { get; set; }
    public double RequestsPerSecond { get; set; }
    public double Median { get; set; }
    public double Percentile90 { get; set; }
    public double Percentile95 { get; set; }
    public double Percentile99 { get; set; }
    public double Slowest { get; set; }
    public bool? Passed { get; set; }
    public string Verdict { get; set; } = "";
    public bool Stopped { get; set; }

    public double ErrorRate => Completed - Unchecked <= 0 ? 0 : 100.0 * Errors / (Completed - Unchecked);

    /// <summary>
    /// Whether the run has response times: some response arrived in full. A run kept before the count was recorded has
    /// them when its 95th percentile is above 0, as no response is timed at 0.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasTimes => Timed is { } timed ? timed > 0 : Percentile95 > 0;

    public static ApiLoadRecord From(ApiLoadSnapshot snapshot) => new()
    {
        StartedAt = snapshot.StartedAt, Collection = snapshot.Collection, CollectionId = snapshot.CollectionId, RequestId = snapshot.RequestId, Target = snapshot.Target,
        Environment = snapshot.Environment, EnvironmentId = snapshot.EnvironmentId, Plan = snapshot.Plan, Seconds = Math.Round(snapshot.Elapsed.TotalSeconds, 3),
        Completed = snapshot.Totals.Completed, Errors = snapshot.Totals.Errors, Timed = snapshot.Totals.Timed, Unchecked = snapshot.Totals.Unchecked, RequestsPerSecond = snapshot.Totals.RequestsPerSecond,
        Median = snapshot.Totals.Median, Percentile90 = snapshot.Totals.Percentile90, Percentile95 = snapshot.Totals.Percentile95, Percentile99 = snapshot.Totals.Percentile99,
        Slowest = snapshot.Totals.Slowest, Passed = snapshot.Verdict.Passed, Verdict = snapshot.Verdict.Text, Stopped = snapshot.Stopped,
    };

    /// <summary>
    /// Whether two runs can be compared: the same request (or the same "every request"), environment and load. A run
    /// that was stopped early is not a fair baseline, and a run where nothing came back has no times to compare.
    /// </summary>
    public bool IsComparableWith(ApiLoadRecord other) =>
        CollectionId == other.CollectionId && RequestId == other.RequestId && EnvironmentId == other.EnvironmentId && Plan.LoadKey == other.Plan.LoadKey;
}

/// <summary>
/// The last <see cref="Kept"/> load runs of each workspace, one JSON file per workspace in a folder of the app's data
/// folder. Unreadable files read as empty and are replaced by the next run, so history can never stop a run.
/// </summary>
public sealed class ApiLoadHistory(string directory)
{
    public const int Kept = 20;
    /// <summary>The file of the runs made with no solution open.</summary>
    public const string NoWorkspaceKey = "no-solution";
    private static readonly JsonSerializerOptions Json = new(ApiJson.Options);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string Directory { get; } = directory;

    public string FileFor(string? workspacePath) =>
        Path.Combine(Directory, (string.IsNullOrWhiteSpace(workspacePath) ? NoWorkspaceKey : LocalHistoryStore.KeyFor(workspacePath)) + ".json");

    /// <summary>The runs kept for a workspace, oldest first.</summary>
    public async Task<IReadOnlyList<ApiLoadRecord>> LoadAsync(string? workspacePath, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadAsync(FileFor(workspacePath), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Keeps a finished run, dropping the oldest beyond <see cref="Kept"/>, and returns the latest earlier run it can be compared with.</summary>
    public async Task<ApiLoadRecord?> AddAsync(string? workspacePath, ApiLoadRecord record, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var path = FileFor(workspacePath);
            var records = (await ReadAsync(path, cancellationToken).ConfigureAwait(false)).ToList();
            var previous = Previous(records, record);
            records.Add(record);
            if (records.Count > Kept) records.RemoveRange(0, records.Count - Kept);
            await AtomicFile.WriteAsync(path, JsonSerializer.SerializeToUtf8Bytes(records, Json), cancellationToken).ConfigureAwait(false);
            return previous;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// The newest run in <paramref name="records"/> (oldest first) that <paramref name="record"/> can be compared with:
    /// not stopped early, and with response times, so a run where every request failed is never the baseline.
    /// </summary>
    public static ApiLoadRecord? Previous(IReadOnlyList<ApiLoadRecord> records, ApiLoadRecord record)
    {
        for (var i = records.Count - 1; i >= 0; i--)
            if (records[i].Id != record.Id && !records[i].Stopped && records[i].Completed > 0 && records[i].HasTimes && records[i].IsComparableWith(record)) return records[i];
        return null;
    }

    private static async Task<IReadOnlyList<ApiLoadRecord>> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) return [];
        try
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
            await using (stream.ConfigureAwait(false))
                return await JsonSerializer.DeserializeAsync<List<ApiLoadRecord>>(stream, Json, cancellationToken).ConfigureAwait(false) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

/// <summary>How a run compares with the one before it.</summary>
public static class ApiLoadComparison
{
    /// <summary>
    /// "95th percentile 412 ms, 18 % slower than the last run", "… 5 % faster …", "… the same as the last run" (within
    /// 1 %), or with no earlier run, just the 95th percentile and that there is nothing to compare with. A run where
    /// no response arrived in full has no times: it says so, and only how its errors compare, never that it was faster.
    /// </summary>
    public static string Describe(ApiLoadRecord current, ApiLoadRecord? previous)
    {
        var now = "95th percentile " + ApiLoadText.Milliseconds(current.Percentile95);
        if (current.Completed == 0) return "No request completed, so there is nothing to compare.";
        if (previous is not null && !previous.HasTimes) previous = null;
        var errors = previous is not null && Math.Abs(current.ErrorRate - previous.ErrorRate) >= 0.1
            ? $" Errors {ApiLoadText.Percent(current.ErrorRate)}, {(current.ErrorRate > previous.ErrorRate ? "up" : "down")} from {ApiLoadText.Percent(previous.ErrorRate)}."
            : "";
        if (!current.HasTimes) return "No response arrived in full, so there are no response times to compare." + errors;
        if (previous is null) return now + "; no earlier run of this request with this load to compare with.";
        var change = (current.Percentile95 - previous.Percentile95) / previous.Percentile95 * 100;
        var rounded = Math.Round(Math.Abs(change));
        if (rounded < 1) return now + ", the same as the last run." + errors;
        return $"{now}, {rounded.ToString("0", CultureInfo.InvariantCulture)} % {(change > 0 ? "slower" : "faster")} than the last run.{errors}";
    }
}
