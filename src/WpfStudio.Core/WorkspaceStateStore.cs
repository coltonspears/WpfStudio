using System.Text.Json;
using WpfStudio.Core.IO;

namespace WpfStudio.Core;

/// <summary>
/// A list kept per workspace in the WpfStudio profile rather than the repository, such as the Task List's own items or
/// pinned file groups. Each workspace gets one JSON file under <c>&lt;data&gt;/&lt;folder&gt;</c>, named by a hash of its path.
/// </summary>
public sealed class WorkspaceStateStore<T>(string folder, string directory)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private readonly string _directory = Path.Combine(directory, folder);
    private string PathFor(string workspacePath)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(workspacePath).ToUpperInvariant())))[..20];
        return Path.Combine(_directory, hash + ".json");
    }
    public async Task<IReadOnlyList<T>> LoadAsync(string workspacePath, CancellationToken token = default)
    {
        var path = PathFor(workspacePath);
        try
        {
            if (!File.Exists(path)) return [];
            // A save moves a new file over this one, and for that moment the file is open with delete access. A read that
            // does not share deletion is refused then, and would come back with nothing although the file has the items.
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
            using var reader = new StreamReader(stream);
            return JsonSerializer.Deserialize<List<T>>(await reader.ReadToEndAsync(token)) ?? [];
        }
        catch (JsonException) { return []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }
    private readonly object _snapshotGate = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly Dictionary<string, long> _written = new(StringComparer.OrdinalIgnoreCase);
    private long _sequence;
    /// <summary>
    /// Writes a snapshot of <paramref name="items"/> taken when this is called. Overlapping saves are written one at a time,
    /// and a snapshot older than one already written is skipped, so the file always ends with the latest call's items.
    /// </summary>
    public async Task SaveAsync(string workspacePath, IEnumerable<T> items, CancellationToken token = default)
    {
        var path = PathFor(workspacePath);
        byte[] bytes;
        long sequence;
        // Taken together, so the newest sequence number always belongs to the newest snapshot.
        lock (_snapshotGate)
        {
            bytes = JsonSerializer.SerializeToUtf8Bytes(items.ToList(), Indented);
            sequence = ++_sequence;
        }
        await _writeGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_written.TryGetValue(path, out var newest) && newest > sequence) return;
            await AtomicFile.WriteAsync(path, bytes, token).ConfigureAwait(false);
            _written[path] = sequence;
        }
        finally { _writeGate.Release(); }
    }
}

/// <summary>A to-do item the user added by hand to the Task List.</summary>
public sealed record UserTaskItem(string Text, bool IsDone = false, string? Path = null, int Line = 0);

/// <summary>A named set of files opened together, such as the files of one feature.</summary>
public sealed record FileGroup(string Name, List<string> Files);
