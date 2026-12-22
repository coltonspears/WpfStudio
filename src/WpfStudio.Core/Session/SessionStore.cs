using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Session;

/// <summary>
/// The tabs each workspace had open, kept in the WpfStudio profile under <c>sessions</c> rather than in the repository: one JSON file
/// per workspace and branch, named <c>&lt;hash of the workspace&gt;-&lt;hash of the branch, or "workspace"&gt;.json</c>, so that all of
/// a workspace's sessions can be found and forgotten together. Files are replaced in one step, as <see cref="AtomicFile"/> does.
/// </summary>
public sealed class SessionStore(string dataDirectory)
{
    public const string FolderName = "sessions";
    private const string WorkspaceOnly = "workspace";
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private readonly object _writeGate = new();
    private readonly Dictionary<string, long> _written = new(StringComparer.OrdinalIgnoreCase);
    private long _sequence;

    public string Directory { get; } = Path.Combine(dataDirectory, FolderName);

    private static string Hash(string text, int length) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..length];
    /// <summary>The part of the file name every session of a workspace shares. Paths compare without case, as Windows does.</summary>
    private static string WorkspacePrefix(string workspace) => Hash(Path.GetFullPath(workspace).ToUpperInvariant(), 20) + "-";

    /// <summary>Branch names are case-sensitive in Git, so their hash is too.</summary>
    public string PathFor(string workspace, string? branch) =>
        Path.Combine(Directory, WorkspacePrefix(workspace) + (branch is null ? WorkspaceOnly : Hash(branch, 16)) + ".json");

    /// <summary>The saved session of a workspace on a branch, or null when there is none or it cannot be read.</summary>
    public async Task<SessionRecord?> LoadAsync(string workspace, string? branch, CancellationToken token = default)
    {
        var path = PathFor(workspace, branch);
        try
        {
            if (!File.Exists(path)) return null;
            var record = JsonSerializer.Deserialize<SessionRecord>(await File.ReadAllTextAsync(path, token).ConfigureAwait(false));
            // A hash shared by two workspaces, however unlikely, must not open one's files in the other.
            if (record is null || record.Workspace is null || !string.Equals(Path.GetFullPath(record.Workspace), Path.GetFullPath(workspace), StringComparison.OrdinalIgnoreCase) || record.Branch != branch) return null;
            return record with { Tabs = record.Tabs ?? [] };
        }
        catch (JsonException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Writes <paramref name="record"/> off the calling thread. Overlapping saves of one session are written one at a time, and a snapshot
    /// older than one already written is skipped, so the file always ends with the latest call's tabs.
    /// </summary>
    public Task SaveAsync(SessionRecord record, CancellationToken token = default)
    {
        var (path, bytes, sequence) = Prepare(record);
        return Task.Run(() => Write(path, bytes, sequence), token);
    }

    /// <summary>Writes <paramref name="record"/> before returning, for when WpfStudio is closing and nothing will wait for a task.</summary>
    public void Save(SessionRecord record)
    {
        var (path, bytes, sequence) = Prepare(record);
        Write(path, bytes, sequence);
    }

    private (string Path, byte[] Bytes, long Sequence) Prepare(SessionRecord record)
    {
        var trimmed = record with { Tabs = SessionPlanner.Trim(record.Tabs) };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(trimmed, Indented);
        return (PathFor(record.Workspace, record.Branch), bytes, Interlocked.Increment(ref _sequence));
    }

    // About a third of a second: a scanner or an indexer that has the file open lets go within milliseconds.
    private static readonly int[] RetryDelays = [10, 25, 50, 100, 200];

    private void Write(string path, byte[] bytes, long sequence)
    {
        lock (_writeGate)
        {
            if (_written.TryGetValue(path, out var newest) && newest > sequence) return;
            System.IO.Directory.CreateDirectory(Directory);
            var temporary = Path.Combine(Directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(temporary, bytes);
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        File.Move(temporary, path, true);
                        break;
                    }
                    catch (Exception exception) when (attempt < RetryDelays.Length && AtomicFile.IsHeldByAnotherProgram(exception))
                    {
                        Thread.Sleep(RetryDelays[attempt]);
                    }
                }
                _written[path] = sequence;
            }
            finally
            {
                try
                {
                    if (File.Exists(temporary)) File.Delete(temporary);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>Deletes every saved session of a workspace, on every branch; returns how many there were.</summary>
    public int Forget(string workspace)
    {
        if (!System.IO.Directory.Exists(Directory)) return 0;
        int count = 0;
        lock (_writeGate)
            foreach (var file in System.IO.Directory.EnumerateFiles(Directory, WorkspacePrefix(workspace) + "*.json"))
                try
                {
                    File.Delete(file);
                    count++;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        return count;
    }

    /// <summary>Deletes the sessions not saved for <paramref name="age"/>: workspaces not opened in that time. Returns how many went.</summary>
    public int Prune(DateTime nowUtc, TimeSpan age)
    {
        if (!System.IO.Directory.Exists(Directory)) return 0;
        int count = 0;
        lock (_writeGate)
            foreach (var file in System.IO.Directory.EnumerateFiles(Directory, "*.json"))
                try
                {
                    if (nowUtc - File.GetLastWriteTimeUtc(file) <= age) continue;
                    File.Delete(file);
                    count++;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        return count;
    }
}

/// <summary>The two choices of the Tabs settings, in <c>session-settings.json</c> in the profile, next to <c>settings.json</c>.</summary>
public sealed class SessionSettingsStore(string dataDirectory)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    public string Path { get; } = System.IO.Path.Combine(dataDirectory, "session-settings.json");

    public async Task<SessionSettings> LoadAsync(CancellationToken token = default)
    {
        try
        {
            return File.Exists(Path) ? JsonSerializer.Deserialize<SessionSettings>(await File.ReadAllTextAsync(Path, token).ConfigureAwait(false)) ?? new() : new();
        }
        catch (JsonException)
        {
            return new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public Task SaveAsync(SessionSettings settings, CancellationToken token = default) =>
        AtomicFile.WriteAsync(Path, JsonSerializer.SerializeToUtf8Bytes(settings, Indented), token);
}
