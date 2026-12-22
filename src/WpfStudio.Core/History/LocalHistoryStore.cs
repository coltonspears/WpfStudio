using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WpfStudio.Core.IO;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.History;

/// <summary>
/// The versions of a workspace's files kept outside the repository, in the user's data folder:
/// <c>history/&lt;workspace key&gt;/objects/&lt;2&gt;/&lt;sha256&gt;</c> holds each distinct text once, compressed, and
/// <c>index.jsonl</c> lists the versions, one JSON line each. The index is the source of truth: a version is listed only
/// after its text is on disk, a line cut short by a crash is ignored, and pruning replaces the whole index in one step
/// before it deletes the texts nothing lists any more. Two WpfStudio windows on one workspace take turns through a lock file.
/// </summary>
public sealed class LocalHistoryStore
{
    /// <summary>
    /// Saves of one file within this time of the first save of their burst keep only the last, so automatic saving does
    /// not fill the list. The window does not slide: saving without pause keeps a version at least this often.
    /// </summary>
    public static readonly TimeSpan CoalesceWindow = TimeSpan.FromSeconds(10);
    private const string IndexFile = "index.jsonl", LockFile = "index.lock", SettingsFile = "settings.json", WorkspaceFile = "workspace.txt", ObjectsFolder = "objects";
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Converters = { new JsonStringEnumConverter() } };
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    /// <summary>How the index's relative paths compare: without case on Windows, as its file system does.</summary>
    public static StringComparer PathComparer { get; } = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeProvider _time;
    // Guarded by _gate: the index as last read, and how many bytes of the file that covers, so a later read only parses what was appended.
    private readonly List<IndexLine> _lines = [];
    private long _indexLength;
    // Guarded by _gate: the first line of the index as last read. Pruning and clearing replace the file with a new one, which starts with a new generation.
    private string? _generation;

    public LocalHistoryStore(string historyRoot, string workspacePath, TimeProvider? time = null, LocalHistoryLimits? limits = null)
    {
        WorkspacePath = Path.GetFullPath(workspacePath);
        WorkspaceFolder = Path.GetDirectoryName(WorkspacePath) ?? WorkspacePath;
        Folder = Path.Combine(historyRoot, KeyFor(WorkspacePath));
        _time = time ?? TimeProvider.System;
        Limits = limits ?? new();
    }

    /// <summary>The solution or project file the history belongs to.</summary>
    public string WorkspacePath { get; }
    /// <summary>The folder whose files are kept: the one that holds <see cref="WorkspacePath"/>.</summary>
    public string WorkspaceFolder { get; }
    /// <summary>Where this workspace's history is on disk.</summary>
    public string Folder { get; }
    public LocalHistoryLimits Limits { get; set; }

    /// <summary>A stable folder name for a workspace path, the same in every session and window.</summary>
    public static string KeyFor(string workspacePath) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(workspacePath).ToUpperInvariant())))[..20].ToLowerInvariant();

    /// <summary>The path relative to the workspace folder with forward slashes, or null for a path outside it.</summary>
    public string? RelativePath(string fullPath)
    {
        string full;
        try
        {
            full = Path.GetFullPath(fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
        var relative = Path.GetRelativePath(WorkspaceFolder, full);
        if (relative == "." || Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || relative.StartsWith("../", StringComparison.Ordinal)) return null;
        // Resolving it back must land on the same file: this also rejects names that only look relative.
        if (!RepositoryPath.TryResolveContained(WorkspaceFolder, relative, out var resolved) || !resolved.Equals(full, PathComparison)) return null;
        return relative.Replace('\\', '/');
    }

    /// <summary>The full path of a workspace-relative path the index lists; null when it would point outside the workspace.</summary>
    public string? FullPath(string relativePath) => RepositoryPath.TryResolveContained(WorkspaceFolder, relativePath, out var full) ? full : null;

    /// <summary>
    /// Keeps <paramref name="text"/> as the newest version of <paramref name="fullPath"/>. Returns the new entry, or null when
    /// nothing was added: the file is outside the workspace, excluded, too large or binary, or the text equals its newest
    /// version. With <paramref name="coalesce"/>, a save that follows a save of the same file replaces it while both are within
    /// <see cref="CoalesceWindow"/> of the first save of that burst. A version kept before a restore, refactoring, discard or outside
    /// change is listed even when it is the text just saved: the save that follows must not replace that save.
    /// </summary>
    public async Task<LocalHistoryEntry?> AddAsync(string fullPath, string text, LocalHistoryReason reason, string? label = null, bool coalesce = false, CancellationToken cancellationToken = default,
        Encoding? encoding = null)
    {
        var (codePage, bom) = StoredEncoding(encoding);
        var relative = RelativePath(fullPath);
        if (relative is null || LocalHistoryRules.IsExcluded(relative) || LocalHistoryRules.IsBinary(text)) return null;
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > Limits.MaxFileBytes) return null;
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Folder);
            await using var held = await LockAsync(cancellationToken).ConfigureAwait(false);
            await RefreshCoreAsync(cancellationToken).ConfigureAwait(false);
            var history = LiveEntries().Where(line => line.Path!.Equals(relative, PathComparison)).ToList();
            var previous = history.LastOrDefault();
            // The same text again says nothing new, except a deletion, which the workspace view lists, and a snapshot taken
            // before the text is replaced: listed after a save, it keeps the next save from replacing that save.
            if (previous is not null && previous.Hash == hash && previous.CodePage == codePage && previous.Bom == bom && !(reason == LocalHistoryReason.Deleted && previous.Reason != LocalHistoryReason.Deleted)
                && !(IsBeforeReplacing(reason) && previous.Reason == LocalHistoryReason.Saved)) return null;
            var now = _time.GetUtcNow();
            string? supersedes = null;
            DateTimeOffset? burstStart = null;
            // The burst is timed from its first save, so a save every few seconds cannot chain one version along for an hour.
            if (coalesce && reason == LocalHistoryReason.Saved && previous is { Reason: LocalHistoryReason.Saved, Label: null }
                && now - (previous.BurstStart ?? previous.Time) < CoalesceWindow)
            {
                supersedes = previous.Id;
                burstStart = previous.BurstStart ?? previous.Time;
                previous = history.Count > 1 ? history[^2] : null;
            }
            int? added = null, removed = null;
            if (previous is not null && await ReadObjectAsync(previous.Hash!, cancellationToken).ConfigureAwait(false) is { } before)
            {
                var diff = await Task.Run(() => TextDiff.Compute(before, text, cancellationToken: cancellationToken, wordSpans: false), cancellationToken).ConfigureAwait(false);
                added = diff.AddedLines;
                removed = diff.RemovedLines;
            }
            await WriteObjectAsync(hash, bytes, cancellationToken).ConfigureAwait(false);
            var line = new IndexLine
            {
                Kind = IndexLine.EntryKind, Id = Guid.NewGuid().ToString("N")[..16], Path = relative, Time = now, Reason = reason,
                Size = bytes.Length, Hash = hash, Label = label, Added = added, Removed = removed, Supersedes = supersedes, BurstStart = burstStart,
                CodePage = codePage, Bom = bom,
            };
            await AppendCoreAsync(line, cancellationToken).ConfigureAwait(false);
            return line.ToEntry();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Names the present moment for the whole workspace.</summary>
    public async Task<LocalHistoryLabel> AddLabelAsync(string name, CancellationToken cancellationToken = default)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("A label needs a name.", nameof(name));
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Folder);
            await using var held = await LockAsync(cancellationToken).ConfigureAwait(false);
            await RefreshCoreAsync(cancellationToken).ConfigureAwait(false);
            var line = new IndexLine { Kind = IndexLine.LabelKind, Label = name, Time = _time.GetUtcNow() };
            await AppendCoreAsync(line, cancellationToken).ConfigureAwait(false);
            return new LocalHistoryLabel(name, line.Time);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Every kept version and label, newest first.</summary>
    public async Task<LocalHistorySnapshot> ReadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await RefreshCoreAsync(cancellationToken).ConfigureAwait(false);
            var entries = LiveEntries().Select(line => line.ToEntry()).Reverse().ToArray();
            var labels = _lines.Where(line => line.Kind == IndexLine.LabelKind && !line.IsForeign && line.Label is not null).Select(line => new LocalHistoryLabel(line.Label!, line.Time)).Reverse().ToArray();
            return new(entries, labels);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The kept versions of one file, newest first.</summary>
    public async Task<IReadOnlyList<LocalHistoryEntry>> EntriesForAsync(string fullPath, CancellationToken cancellationToken = default)
    {
        if (RelativePath(fullPath) is not { } relative) return [];
        var snapshot = await ReadAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.Entries.Where(entry => entry.Path.Equals(relative, PathComparison)).ToArray();
    }

    /// <summary>The text of a kept version; null when it was pruned or cannot be read.</summary>
    public Task<string?> ReadTextAsync(LocalHistoryEntry entry, CancellationToken cancellationToken = default) => ReadObjectAsync(entry.Hash, cancellationToken);

    /// <summary>
    /// Applies <see cref="Limits"/>: versions older than the retention period, beyond the per-file count or, oldest first,
    /// beyond the workspace size are removed from the index, which is replaced in one step; then the texts no version
    /// lists any more are deleted. A crash in between leaves texts behind for the next pass, never a version without its text.
    /// </summary>
    public async Task<LocalHistoryPruneResult> PruneAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Directory.Exists(Folder)) return new(0, 0, 0);
            await using var held = await LockAsync(cancellationToken).ConfigureAwait(false);
            await RefreshCoreAsync(cancellationToken).ConfigureAwait(false);
            return await Task.Run(() => PruneCoreAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// What a prune under <paramref name="limits"/> would remove now, without removing anything: asked before the user
    /// shortens the retention period. A file counts as deleted when it is no longer on disk and none of its versions would stay.
    /// </summary>
    public async Task<LocalHistoryPruneForecast> ForecastPruneAsync(LocalHistoryLimits limits, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await RefreshCoreAsync(cancellationToken).ConfigureAwait(false);
            var live = LiveEntries().ToList();
            var (keep, _, _) = Plan(limits, live);
            var keptFiles = live.Where(keep.Contains).Select(line => line.Path!).ToHashSet(PathComparer);
            var removed = live.Where(line => !keep.Contains(line)).ToList();
            var files = removed.Select(line => line.Path!).Distinct(PathComparer).ToList();
            var deleted = await Task.Run(() => files.Count(file => !keptFiles.Contains(file) && (FullPath(file) is not { } full || !File.Exists(full))), cancellationToken).ConfigureAwait(false);
            return new(removed.Count, files.Count, deleted);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<LocalHistoryPruneResult> PruneCoreAsync(CancellationToken cancellationToken)
    {
        var limits = Limits;
        var cutoff = _time.GetUtcNow() - TimeSpan.FromDays(limits.RetentionDays);
        var live = LiveEntries().ToList();
        var (keep, references, sizeOf) = Plan(limits, live);
        var labels = _lines.Where(line => line.Kind == IndexLine.LabelKind && !line.IsForeign && line.Time >= cutoff).ToList();
        var removedEntries = live.Count - keep.Count;
        // A line this build cannot read, written by a newer one, is kept as it is, and so is the text it names.
        foreach (var line in _lines.Where(line => line.IsForeign && line.Hash is not null)) references[line.Hash!] = references.GetValueOrDefault(line.Hash!) + 1;
        // Superseded lines, lines of entries removed here and expired labels all go; the rewrite is skipped when nothing would change.
        var rewritten = _lines.Where(line => line.IsForeign || (line.Kind == IndexLine.EntryKind ? keep.Contains(line) : labels.Contains(line))).ToList();
        if (rewritten.Count != _lines.Count)
        {
            var generation = NewGeneration();
            var builder = new StringBuilder(JsonSerializer.Serialize(generation, Json)).Append('\n');
            // Every line as it was read, so properties a newer build added stay.
            foreach (var line in rewritten) builder.Append(line.Raw ?? JsonSerializer.Serialize(line, Json)).Append('\n');
            var bytes = Encoding.UTF8.GetBytes(builder.ToString());
            await AtomicFile.WriteAsync(Path.Combine(Folder, IndexFile), bytes, cancellationToken, writeThrough: true).ConfigureAwait(false);
            _lines.Clear();
            _lines.AddRange(rewritten);
            _indexLength = bytes.Length;
            _generation = generation.Id;
        }
        var removedObjects = 0;
        var objects = Path.Combine(Folder, ObjectsFolder);
        if (Directory.Exists(objects))
            foreach (var file in Directory.EnumerateFiles(objects, "*", SearchOption.AllDirectories).ToArray())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = Path.GetFileName(file);
                if (references.ContainsKey(name)) continue;
                // A temporary file of a write still under way in another window is not ours to remove yet.
                if (name.StartsWith('.') && _time.GetUtcNow() - File.GetLastWriteTimeUtc(file) < TimeSpan.FromHours(1)) continue;
                try
                {
                    File.Delete(file);
                    removedObjects++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        return new(removedEntries, removedObjects, references.Keys.Sum(sizeOf));
    }

    // Called with _gate held: the live versions a prune under these limits keeps, how many of them use each text, and the stored size of a text.
    private (HashSet<IndexLine> Keep, Dictionary<string, int> References, Func<string, long> SizeOf) Plan(LocalHistoryLimits limits, List<IndexLine> live)
    {
        var cutoff = _time.GetUtcNow() - TimeSpan.FromDays(limits.RetentionDays);
        var keep = new HashSet<IndexLine>(ReferenceEqualityComparer.Instance);
        foreach (var file in live.Where(line => line.Time >= cutoff).GroupBy(line => line.Path!, PathComparer))
            foreach (var line in file.TakeLast(Math.Max(1, limits.MaxEntriesPerFile))) keep.Add(line);
        // Oldest first until the distinct texts fit; a text shared by several versions counts once.
        var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
        long SizeOf(string hash)
        {
            if (sizes.TryGetValue(hash, out var size)) return size;
            try
            {
                size = new FileInfo(ObjectPath(hash)).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                size = 0;
            }
            return sizes[hash] = size;
        }
        var kept = live.Where(keep.Contains).ToList();
        var references = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in kept) references[line.Hash!] = references.GetValueOrDefault(line.Hash!) + 1;
        var total = references.Keys.Sum(SizeOf);
        foreach (var line in kept.OrderBy(line => line.Time))
        {
            if (total <= limits.MaxWorkspaceBytes) break;
            keep.Remove(line);
            if (--references[line.Hash!] == 0)
            {
                references.Remove(line.Hash!);
                total -= SizeOf(line.Hash!);
            }
        }
        return (keep, references, SizeOf);
    }

    /// <summary>Deletes every kept version and label of this workspace; the retention setting stays.</summary>
    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Directory.Exists(Folder)) return;
            await using var held = await LockAsync(cancellationToken).ConfigureAwait(false);
            // The empty index first: if deleting the texts fails halfway, nothing lists the ones that are left.
            await AtomicFile.WriteAsync(Path.Combine(Folder, IndexFile), [], cancellationToken, writeThrough: true).ConfigureAwait(false);
            _lines.Clear();
            _indexLength = 0;
            _generation = null;
            var objects = Path.Combine(Folder, ObjectsFolder);
            if (Directory.Exists(objects)) await Task.Run(() => Directory.Delete(objects, recursive: true), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Reads the retention the user chose for this workspace into <see cref="Limits"/>.</summary>
    public async Task LoadSettingsAsync(CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(Folder, SettingsFile);
        try
        {
            if (!File.Exists(path)) return;
            var settings = JsonSerializer.Deserialize<StoredSettings>(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false), Json);
            if (settings is not null && LocalHistoryLimits.RetentionChoices.Contains(settings.RetentionDays)) Limits = Limits with { RetentionDays = settings.RetentionDays };
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Keeps versions for <paramref name="days"/> from now on; the next prune applies it.</summary>
    public async Task SetRetentionDaysAsync(int days, CancellationToken cancellationToken = default)
    {
        if (!LocalHistoryLimits.RetentionChoices.Contains(days)) throw new ArgumentOutOfRangeException(nameof(days), days, "Choose 7, 14, 30 or 90 days.");
        Limits = Limits with { RetentionDays = days };
        await AtomicFile.WriteAsync(Path.Combine(Folder, SettingsFile), JsonSerializer.SerializeToUtf8Bytes(new StoredSettings(days), Json), cancellationToken).ConfigureAwait(false);
        // Says which workspace the folder belongs to, for someone looking at it in File Explorer.
        var marker = Path.Combine(Folder, WorkspaceFile);
        if (!File.Exists(marker)) await File.WriteAllTextAsync(marker, WorkspacePath, cancellationToken).ConfigureAwait(false);
    }

    // UTF-8 without a byte order mark, the common case, is stored as nothing.
    private static (int? CodePage, bool? Bom) StoredEncoding(Encoding? encoding)
    {
        if (encoding is null) return (null, null);
        var bom = encoding.GetPreamble().Length > 0;
        return encoding.CodePage == 65001 && !bom ? (null, null) : (encoding.CodePage, bom ? true : null);
    }

    private static Encoding? EncodingOf(int? codePage, bool? bom)
    {
        var mark = bom == true;
        try
        {
            return codePage switch
            {
                null or 65001 => mark ? new UTF8Encoding(true) : null,
                1200 => new UnicodeEncoding(bigEndian: false, byteOrderMark: mark),
                1201 => new UnicodeEncoding(bigEndian: true, byteOrderMark: mark),
                12000 => new UTF32Encoding(bigEndian: false, byteOrderMark: mark),
                12001 => new UTF32Encoding(bigEndian: true, byteOrderMark: mark),
                { } page => CodePagesEncodingProvider.Instance.GetEncoding(page) ?? Encoding.GetEncoding(page),
            };
        }
        // A code page this computer does not have: the text is still readable, and is written back as UTF-8.
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>A version kept because the text is about to be replaced by something other than the user's typing.</summary>
    private static bool IsBeforeReplacing(LocalHistoryReason reason) => reason is LocalHistoryReason.BeforeRestore or LocalHistoryReason.BeforeRefactor
        or LocalHistoryReason.BeforeDiscard or LocalHistoryReason.BeforeExternalChange;

    private IEnumerable<IndexLine> LiveEntries()
    {
        var superseded = _lines.Where(line => line.Supersedes is not null).Select(line => line.Supersedes!).ToHashSet(StringComparer.Ordinal);
        return _lines.Where(line => line.Kind == IndexLine.EntryKind && !line.IsForeign && !superseded.Contains(line.Id!));
    }

    // Called with _gate held. Parses only what was appended since the last read, unless another window replaced the file.
    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        var path = Path.Combine(Folder, IndexFile);
        if (!File.Exists(path))
        {
            _lines.Clear();
            _indexLength = 0;
            _generation = null;
            return;
        }
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
        var length = stream.Length;
        var generation = await ReadGenerationAsync(stream, cancellationToken).ConfigureAwait(false);
        if (length < _indexLength || generation != _generation)
        {
            _lines.Clear();
            _indexLength = 0;
            _generation = generation;
        }
        if (length == _indexLength) return;
        stream.Position = _indexLength;
        var buffer = new byte[length - _indexLength];
        await stream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
        // Only whole lines are taken; an unfinished last line is read again once it is complete, or skipped as damaged.
        var complete = buffer.AsSpan().LastIndexOf((byte)'\n') + 1;
        foreach (var raw in Encoding.UTF8.GetString(buffer, 0, complete).Split('\n'))
            if (Parse(raw) is { } line) _lines.Add(line);
        _indexLength += complete;
    }

    private static async Task<string?> ReadGenerationAsync(FileStream stream, CancellationToken cancellationToken)
    {
        var head = new byte[Math.Min(stream.Length, 256)];
        stream.Position = 0;
        await stream.ReadExactlyAsync(head, cancellationToken).ConfigureAwait(false);
        var end = Array.IndexOf(head, (byte)'\n');
        if (end < 0) return null;
        try
        {
            return JsonSerializer.Deserialize<IndexLine>(head.AsSpan(0, end), Json) is { Kind: IndexLine.GenerationKind, Id: { } id } ? id : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private IndexLine NewGeneration() => new() { Kind = IndexLine.GenerationKind, Id = Guid.NewGuid().ToString("N"), Time = _time.GetUtcNow() };

    private static async Task<bool> EndsWithNewLineAsync(FileStream stream, CancellationToken cancellationToken)
    {
        var one = new byte[1];
        stream.Position = stream.Length - 1;
        return await stream.ReadAsync(one, cancellationToken).ConfigureAwait(false) == 1 && one[0] == (byte)'\n';
    }

    /// <summary>
    /// A line of the index, kept with its text. A JSON object this build cannot read as a version or label, such as a reason or
    /// kind a newer build added, is kept as foreign: never listed, never pruned, and written back unchanged. Anything else is damage and is skipped.
    /// </summary>
    private static IndexLine? Parse(string raw)
    {
        if (raw.Length == 0) return null;
        IndexLine? line;
        try
        {
            line = JsonSerializer.Deserialize<IndexLine>(raw, Json);
        }
        catch (JsonException)
        {
            line = null;
        }
        if (line is not null)
        {
            line.Raw = raw;
            if (line.Kind == IndexLine.GenerationKind) return null;
            if (line.Kind == IndexLine.LabelKind && line.Label is not null) return line;
            if (line.Kind == IndexLine.EntryKind && line.Id is not null && line.Path is not null && line.Hash is { Length: 64 } && Enum.IsDefined(line.Reason)) return line;
        }
        try
        {
            using var document = JsonDocument.Parse(raw);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            var kind = document.RootElement.TryGetProperty(nameof(IndexLine.Kind), out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
            if (kind == IndexLine.GenerationKind) return null;
            var hash = document.RootElement.TryGetProperty(nameof(IndexLine.Hash), out var h) && h.ValueKind == JsonValueKind.String && h.GetString() is { Length: 64 } value
                && value.All(char.IsAsciiHexDigit) ? value : null;
            return new IndexLine { Kind = kind ?? "", Hash = hash, Raw = raw, IsForeign = true };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Called with _gate and the lock file held, after a refresh: a line cut short by a crash gets its line end first, so the new line stays whole.
    private async Task AppendCoreAsync(IndexLine line, CancellationToken cancellationToken)
    {
        var path = Path.Combine(Folder, IndexFile);
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(line, Json) + "\n");
        await using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
        if (stream.Length == 0)
        {
            var generation = NewGeneration();
            bytes = [.. Encoding.UTF8.GetBytes(JsonSerializer.Serialize(generation, Json) + "\n"), .. bytes];
            _lines.Clear();
            _generation = generation.Id;
        }
        else if (!await EndsWithNewLineAsync(stream, cancellationToken).ConfigureAwait(false)) bytes = [(byte)'\n', .. bytes];
        stream.Position = stream.Length;
        await stream.WriteAsync(bytes, CancellationToken.None).ConfigureAwait(false);
        await stream.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        _lines.Add(line);
        _indexLength = stream.Length;
    }

    private string ObjectPath(string hash) => Path.Combine(Folder, ObjectsFolder, hash[..2], hash);

    private async Task WriteObjectAsync(string hash, byte[] bytes, CancellationToken cancellationToken)
    {
        var path = ObjectPath(hash);
        if (File.Exists(path)) return;
        using var compressed = new MemoryStream();
        await using (var gzip = new GZipStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            await gzip.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        // On disk before the index line that names it is appended: after a power cut the index may lack its newest line, but
        // never names a text that is empty or missing.
        await AtomicFile.WriteAsync(path, compressed.ToArray(), cancellationToken, writeThrough: true).ConfigureAwait(false);
    }

    private async Task<string?> ReadObjectAsync(string hash, CancellationToken cancellationToken)
    {
        if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigit)) return null;
        try
        {
            await using var file = new FileStream(ObjectPath(hash), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
            await using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var reader = new StreamReader(gzip, new UTF8Encoding(false));
            return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>
    /// Holds the lock file while the index changes, so another window on the same workspace waits instead of
    /// interleaving its writes. Waits up to ten seconds for the other window to finish.
    /// </summary>
    private async Task<FileStream> LockAsync(CancellationToken cancellationToken)
    {
        var path = Path.Combine(Folder, LockFile);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.None);
            }
            catch (IOException) when (attempt < 200)
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private sealed record StoredSettings(int RetentionDays);

    /// <summary>One line of the index: a version (<see cref="EntryKind"/>), a label (<see cref="LabelKind"/>), or the first line that tells one index file from its replacement.</summary>
    private sealed class IndexLine
    {
        public const string EntryKind = "entry", LabelKind = "label", GenerationKind = "generation";
        public string Kind { get; set; } = EntryKind;
        public string? Id { get; set; }
        public string? Path { get; set; }
        public DateTimeOffset Time { get; set; }
        public LocalHistoryReason Reason { get; set; }
        public long Size { get; set; }
        public string? Hash { get; set; }
        public string? Label { get; set; }
        public int? Added { get; set; }
        public int? Removed { get; set; }
        /// <summary>The save this one replaced, as several automatic saves in a row become one version.</summary>
        public string? Supersedes { get; set; }
        /// <summary>When the first save of the burst this save replaced was made; null for a save that replaced none.</summary>
        public DateTimeOffset? BurstStart { get; set; }
        /// <summary>The code page the file was in; null for UTF-8.</summary>
        public int? CodePage { get; set; }
        /// <summary>True when the file started with a byte order mark.</summary>
        public bool? Bom { get; set; }

        /// <summary>The line as it was read from the index; null for a line this window wrote.</summary>
        [JsonIgnore]
        public string? Raw { get; set; }

        /// <summary>A line this build cannot read, from a newer build: kept and written back as it is.</summary>
        [JsonIgnore]
        public bool IsForeign { get; set; }

        public LocalHistoryEntry ToEntry() => new(Id!, Path!, Time, Reason, Size, Hash!, Label, Added, Removed, EncodingOf(CodePage, Bom));
    }
}
