using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WpfStudio.Api.Models;
using WpfStudio.Core.IO;

namespace WpfStudio.Api.History;

/// <summary>
/// Where the responses of saved requests are kept: one file per request, in a folder of their own for each solution, so
/// the answers a local server gave for one solution do not mix with another's. The folder is bounded: past
/// <see cref="MaxFiles"/> files or <see cref="MaxBytes"/> in all, the histories used longest ago are removed.
/// </summary>
public sealed class ResponseHistoryStore
{
    public const int MaxFiles = 200;
    public const long MaxBytes = 64L * 1024 * 1024;
    private const string NoWorkspace = "no-solution";
    private readonly SemaphoreSlim _writes = new(1, 1);
    private readonly TimeProvider _time;

    /// <param name="root">The folder that holds a folder per solution.</param>
    /// <param name="workspacePath">The open solution or project; null when none is open.</param>
    /// <param name="time">Optional clock used to timestamp set-aside unreadable files.</param>
    public ResponseHistoryStore(string root, string? workspacePath, TimeProvider? time = null)
    {
        Directory = Path.Combine(root, ScopeOf(workspacePath));
        _time = time ?? TimeProvider.System;
    }

    public string Directory { get; }

    /// <summary>A short, stable folder name for a solution: its file name and a hash of its full path.</summary>
    public static string ScopeOf(string? workspacePath)
    {
        if (string.IsNullOrWhiteSpace(workspacePath)) return NoWorkspace;
        var full = Path.GetFullPath(workspacePath);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(OperatingSystem.IsWindows() ? full.ToUpperInvariant() : full)))[..16].ToLowerInvariant();
        var name = new string(Path.GetFileNameWithoutExtension(full).Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.').Take(40).ToArray());
        return (name.Length == 0 ? "solution" : name) + "-" + hash;
    }

    /// <summary>The request's history, newest first; empty when it has none or its file cannot be read.</summary>
    public async Task<ResponseHistoryFile> LoadAsync(string requestId, CancellationToken cancellationToken = default)
    {
        var path = PathOf(requestId);
        var empty = new ResponseHistoryFile { RequestId = requestId };
        if (!File.Exists(path)) return empty;
        try
        {
            await using var stream = File.OpenRead(path);
            var file = await JsonSerializer.DeserializeAsync<ResponseHistoryFile>(stream, ApiJson.Options, cancellationToken).ConfigureAwait(false) ?? empty;
            file.RequestId = requestId;
            file.Entries.RemoveAll(entry => entry is null);
            return file;
        }
        catch (JsonException)
        {
            // Kept under another name rather than replaced by the next save, as the other API client files are.
            try
            {
                File.Move(path, $"{path}.unreadable-{_time.GetLocalNow():yyyyMMdd-HHmmss}");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            return empty;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return empty;
        }
    }

    /// <summary>Writes the history, or removes its file when it is empty, then keeps the folder within its bounds.</summary>
    public async Task SaveAsync(ResponseHistoryFile file, CancellationToken cancellationToken = default)
    {
        await _writes.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var path = PathOf(file.RequestId);
            if (file.Entries.Count == 0)
            {
                if (File.Exists(path)) File.Delete(path);
                return;
            }
            await AtomicFile.WriteAsync(path, JsonSerializer.SerializeToUtf8Bytes(file, ApiJson.Options), cancellationToken).ConfigureAwait(false);
            Prune(keep: path);
        }
        finally
        {
            _writes.Release();
        }
    }

    /// <summary>Forgets a request's responses, examples included.</summary>
    public async Task DeleteAsync(string requestId, CancellationToken cancellationToken = default)
    {
        await _writes.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var path = PathOf(requestId);
            if (File.Exists(path)) File.Delete(path);
        }
        finally
        {
            _writes.Release();
        }
    }

    private void Prune(string keep)
    {
        if (!System.IO.Directory.Exists(Directory)) return;
        var files = new DirectoryInfo(Directory).EnumerateFiles("*.json").OrderByDescending(file => file.LastWriteTimeUtc).ToList();
        long total = 0;
        var count = 0;
        foreach (var file in files)
        {
            total += file.Length;
            count++;
            if (count <= MaxFiles && total <= MaxBytes || string.Equals(file.FullName, Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                file.Delete();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }

    // Ids are generated, but one copied in by hand must not be able to name a path outside the folder.
    private string PathOf(string requestId)
    {
        var safe = new string(requestId.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        return safe.Length == 0 ? throw new ArgumentException("A request id must contain letters or digits.", nameof(requestId)) : Path.Combine(Directory, safe + ".json");
    }
}
