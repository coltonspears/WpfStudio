using System.Text.Json;
using WpfStudio.Api.History;
using WpfStudio.Api.Models;
using WpfStudio.Core.IO;

namespace WpfStudio.Api.Testing;

/// <summary>What the runner remembers of a collection's last data run: the file, and the rows that failed in it.</summary>
public sealed class ApiDataRunMemory
{
    public string DataFile { get; set; } = "";
    /// <summary>Rows, by index, where a request failed or could not be sent in the last run with this file.</summary>
    public List<int> FailedRows { get; set; } = [];
    /// <summary>The file's size and time of last change when those rows failed: in a file changed since, they are forgotten.</summary>
    public long Length { get; set; }
    public DateTime WrittenUtc { get; set; }
    public DateTimeOffset UsedAt { get; set; }

    /// <summary>The failed rows, if the file is still the one they failed in.</summary>
    public IReadOnlyList<int> FailedRowsIn(FileInfo file) => file.Exists && file.Length == Length && file.LastWriteTimeUtc == WrittenUtc ? FailedRows : [];
}

/// <summary>
/// The collection runner's small settings file for one solution: for each collection, the data file it last ran with and
/// which rows failed. It is kept in the API client's own folder, one file per solution as the response history is, and
/// not in the repository: it holds paths on this computer, and the collections are this person's own. A file that
/// cannot be read is treated as empty, since it holds only reminders, and is replaced at the next save.
/// </summary>
public sealed class ApiDataRunSettings(string filePath)
{
    public const int MaxCollections = 100;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string FilePath { get; } = filePath;

    /// <param name="apiDirectory">The API client's folder, where collections are kept.</param>
    /// <param name="workspace">The open solution's file or folder; null when none is open.</param>
    public static string PathFor(string apiDirectory, string? workspace) => Path.Combine(apiDirectory, "data-runs", ResponseHistoryStore.ScopeOf(workspace) + ".json");

    public async Task<ApiDataRunMemory?> LoadAsync(string collectionId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return (await ReadAsync(cancellationToken).ConfigureAwait(false)).Collections.GetValueOrDefault(collectionId);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Remembers the collection's data run, or forgets it when <paramref name="memory"/> is null.</summary>
    public async Task SaveAsync(string collectionId, ApiDataRunMemory? memory, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var contents = await ReadAsync(cancellationToken).ConfigureAwait(false);
            if (memory is null)
            {
                if (!contents.Collections.Remove(collectionId)) return;
            }
            else
            {
                memory.UsedAt = DateTimeOffset.Now;
                contents.Collections[collectionId] = memory;
            }
            foreach (var stale in contents.Collections.OrderByDescending(entry => entry.Value.UsedAt).Skip(MaxCollections).Select(entry => entry.Key).ToList()) contents.Collections.Remove(stale);
            await AtomicFile.WriteAsync(FilePath, JsonSerializer.SerializeToUtf8Bytes(contents, ApiJson.Options), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<ApiDataRunSettingsFile> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(FilePath)) return new();
        try
        {
            await using var stream = File.OpenRead(FilePath);
            var contents = await JsonSerializer.DeserializeAsync<ApiDataRunSettingsFile>(stream, ApiJson.Options, cancellationToken).ConfigureAwait(false) ?? new();
            contents.Collections ??= [];
            return contents;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }
}

/// <summary>The settings file as saved.</summary>
internal sealed class ApiDataRunSettingsFile
{
    public Dictionary<string, ApiDataRunMemory> Collections { get; set; } = [];
}
