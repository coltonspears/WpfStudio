using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Threading;

namespace WpfStudio.App.ViewModels;

/// <summary>What was above a file's declarations when the text with this hash was last counted.</summary>
public sealed record RememberedCounts(string Path, string TextHash, IReadOnlyList<CodeLensEntry> Entries);

/// <summary>
/// The reference counts the open solution's files last had, kept from one session to the next. Counting has to wait for the
/// language services, so a file whose text is still the same shows these until it has been counted again. Used on the UI thread.
/// </summary>
public sealed class ReferenceCountMemory(WorkspaceStateStore<RememberedCounts> store) : IDisposable
{
    /// <summary>The files counted most recently. Anyone's open tabs fit in this several times over.</summary>
    internal const int MaximumFiles = 100;
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(2);
    private readonly SerialDebouncedWork _saving = new();
    // The one counted last comes last.
    private readonly List<RememberedCounts> _files = [];
    private string? _workspace;
    private bool _unsaved;

    /// <summary>Switches to another solution's counts, or to none. True when there may be some to show that were not known before.</summary>
    public async Task<bool> OpenAsync(string? workspacePath)
    {
        if (string.Equals(workspacePath, _workspace, StringComparison.OrdinalIgnoreCase)) return false;
        var saved = SaveAsync();
        _workspace = workspacePath;
        _files.Clear();
        await saved;
        if (workspacePath is null) return false;
        var remembered = await Task.Run(() => store.LoadAsync(workspacePath));
        if (!string.Equals(workspacePath, _workspace, StringComparison.OrdinalIgnoreCase)) return false;
        // A file counted while these were read is newer than what they say about it.
        var counted = _files.Select(file => file.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _files.InsertRange(0, remembered.Where(file => !counted.Contains(file.Path)));
        return remembered.Count > 0;
    }

    /// <summary>What this text of the file was last seen with, or null when it has changed since or was never counted.</summary>
    public IReadOnlyList<CodeLensEntry>? For(string path, string text) =>
        Find(path) is { } file && file.TextHash == HashOf(text) ? file.Entries : null;

    public void Remember(string path, string text, IReadOnlyList<CodeLensEntry> entries)
    {
        if (_workspace is null) return;
        if (Find(path) is { } previous) _files.Remove(previous);
        _files.Add(new(path, HashOf(text), entries));
        if (_files.Count > MaximumFiles) _files.RemoveAt(0);
        _unsaved = true;
        var workspace = _workspace;
        var files = _files.ToArray();
        _saving.ScheduleBackgroundAsync(SaveDelay, token => WriteAsync(workspace, files, token)).Forget();
    }

    /// <summary>Writes now what would otherwise be written in a moment.</summary>
    public Task SaveAsync()
    {
        _saving.Cancel();
        if (!_unsaved || _workspace is not { } workspace) return Task.CompletedTask;
        _unsaved = false;
        var files = _files.ToArray();
        return Task.Run(() => WriteAsync(workspace, files, CancellationToken.None));
    }

    private async Task WriteAsync(string workspace, RememberedCounts[] files, CancellationToken token)
    {
        try
        {
            await store.SaveAsync(workspace, files, token);
        }
        // The next start then waits for its counts, as it does the first time.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private RememberedCounts? Find(string path) => _files.Find(file => file.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    private static string HashOf(string text) => Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(text.AsSpan())));

    public void Dispose() => _saving.Dispose();
}
