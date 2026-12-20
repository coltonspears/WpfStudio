using WpfStudio.Core.IO;

namespace WpfStudio.Core.Imaging.SnapshotCompare;

/// <summary>What a comparison of a view with its snapshot found.</summary>
public enum SnapshotStatus { Unchanged, Changed, New, Missing, Failed }

/// <summary>The result of checking one render against its approved picture, with a line that says it in words.</summary>
public sealed record SnapshotOutcome(SnapshotStatus Status, string Message, SnapshotComparison? Comparison = null)
{
    /// <summary>
    /// Decodes and compares the two pictures. Slow enough for a large view that it belongs on a background thread;
    /// safe on any thread. <paramref name="approvedPng"/> null means nothing was approved yet.
    /// </summary>
    public static SnapshotOutcome Evaluate(byte[]? approvedPng, byte[]? currentPng, SnapshotCompareOptions? options = null, bool keepMask = false, IFormatProvider? culture = null)
    {
        if (currentPng is null || currentPng.Length == 0) return new(SnapshotStatus.Failed, "The view did not render.");
        SnapshotImage current;
        try
        {
            current = SnapshotPng.Decode(currentPng);
        }
        catch (InvalidDataException exception)
        {
            return new(SnapshotStatus.Failed, "The render could not be read: " + exception.Message);
        }
        if (approvedPng is null) return new(SnapshotStatus.New, "No approved snapshot yet.");
        SnapshotImage approved;
        try
        {
            approved = SnapshotPng.Decode(approvedPng);
        }
        catch (InvalidDataException exception)
        {
            return new(SnapshotStatus.Failed, "The approved snapshot could not be read: " + exception.Message);
        }
        var comparison = SnapshotComparer.Compare(approved, current, options, keepMask);
        return new(comparison.IsUnchanged ? SnapshotStatus.Unchanged : SnapshotStatus.Changed, comparison.Describe(culture), comparison);
    }
}

/// <summary>
/// One project's snapshot folder: the pictures and <c>snapshots.json</c>. Pictures and index are each replaced in one
/// step, so an interrupted approval leaves either the old snapshot or the new one. Approvals through one store are
/// written one at a time, and each reads the index again first, so an edit made to the file in between is kept.
/// </summary>
public sealed class SnapshotStore(string folder)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string Folder { get; } = Path.GetFullPath(folder);
    public string IndexPath => Path.Combine(Folder, SnapshotIndex.FileName);

    /// <summary>The index, or an empty one when the folder has none yet. Throws <see cref="InvalidDataException"/> for a damaged file.</summary>
    public async Task<SnapshotIndex> LoadAsync(CancellationToken token = default)
    {
        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(IndexPath, token).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return SnapshotIndex.Empty;
        }
        catch (DirectoryNotFoundException)
        {
            return SnapshotIndex.Empty;
        }
        return SnapshotIndex.Parse(bytes);
    }

    /// <summary>The full path of an entry's picture; throws when the index points outside the folder.</summary>
    public string PathOf(SnapshotEntry entry) => SnapshotIndex.IsSafeRelative(entry.File) && RepositoryPath.TryResolveContained(Folder, entry.File, out var path)
        ? path : throw new InvalidDataException($"The snapshot file \"{entry.File}\" is outside the snapshot folder.");

    /// <summary>The approved picture, or null when its file is gone.</summary>
    public async Task<byte[]?> ReadAsync(SnapshotEntry entry, CancellationToken token = default)
    {
        try
        {
            return await File.ReadAllBytesAsync(PathOf(entry), token).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Keeps <paramref name="png"/> as the approved look of a view in a scenario, replacing an earlier approval for the
    /// same pair. Only the caller decides that a replacement is wanted; this never runs on its own.
    /// </summary>
    public async Task<SnapshotEntry> ApproveAsync(string view, SnapshotSettings settings, byte[] png, DateTimeOffset approved, string? commit, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(view);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(png);
        view = view.Replace('\\', '/');
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var index = await LoadAsync(token).ConfigureAwait(false);
            var existing = index.Find(view, settings.Scenario);
            string file = existing is not null && SnapshotIndex.IsSafeRelative(existing.File) ? existing.File : SnapshotNaming.FileFor(view, settings.Scenario, index.Entries);
            var entry = new SnapshotEntry(existing?.View ?? view, file, settings, new DateTimeOffset(approved.UtcDateTime.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero), commit);
            await AtomicFile.WriteAsync(PathOf(entry), png, token).ConfigureAwait(false);
            await AtomicFile.WriteAsync(IndexPath, index.With(entry).ToJson(), token).ConfigureAwait(false);
            return entry;
        }
        finally
        {
            _gate.Release();
        }
    }
}
