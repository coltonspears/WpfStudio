using System.Text;
using System.Text.Json;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Layout;

/// <summary>One layout as the lists show it. <see cref="IsSaved"/> is false for a built-in layout not used yet, and always for Default.</summary>
public sealed record WindowLayoutInfo(string Name, bool IsBuiltIn, bool IsSaved);

/// <summary>Every layout in the person's order, and the rules that switch between them.</summary>
public sealed record WindowLayoutCatalog(IReadOnlyList<WindowLayoutInfo> Layouts, WindowLayoutRules Rules)
{
    public IReadOnlyList<string> Names => [.. Layouts.Select(layout => layout.Name)];
    public WindowLayoutInfo? Find(string? name) => Layouts.FirstOrDefault(layout => WindowLayoutNames.Same(layout.Name, name));
}

/// <summary>
/// The named window layouts: one file per layout plus a small index (order, names and the switching rules), all in one
/// folder beside the window's saved layout. Each write replaces its file in one step. Calls are taken one at a time, so a
/// layout saved back when debugging ends cannot interleave with a rename made at the same moment.
/// </summary>
public sealed class WindowLayoutStore(string directory)
{
    private const string IndexFile = "layouts.json";
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Index? _index;

    public string Directory { get; } = directory;

    public Task<WindowLayoutCatalog> LoadAsync(CancellationToken cancellationToken = default) => Locked(async () => Catalog(await IndexAsync(cancellationToken)), cancellationToken);

    /// <summary>The saved arrangement, or null when the layout has none (Default, a built-in layout not used yet, a missing or unreadable file).</summary>
    public Task<string?> ReadAsync(string name, CancellationToken cancellationToken = default) => Locked(async () =>
    {
        var entry = Find(await IndexAsync(cancellationToken), name);
        if (entry?.File is not { } file) return null;
        try
        {
            return await File.ReadAllTextAsync(Path.Combine(Directory, file), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }, cancellationToken);

    /// <summary>Saves an arrangement under a name, replacing the layout of that name or adding one at the end of the list.</summary>
    public Task<WindowLayoutCatalog> SaveAsync(string name, string arrangement, CancellationToken cancellationToken = default) => Locked(async () =>
    {
        name = WindowLayoutNames.Clean(name);
        if (WindowLayoutNames.Problem(name) is { } problem) throw new ArgumentException(problem, nameof(name));
        if (WindowLayoutNames.Same(name, WindowLayoutNames.Default)) throw new InvalidOperationException("Default is the window's own layout and cannot be replaced. Choose another name.");
        var index = await IndexAsync(cancellationToken);
        var entry = Find(index, name);
        var file = entry?.File ?? FileNameFor(name, index.Layouts.Select(layout => layout.File).OfType<string>());
        await AtomicFile.WriteAsync(Path.Combine(Directory, file), Encoding.UTF8.GetBytes(arrangement), cancellationToken).ConfigureAwait(false);
        if (entry?.File is null)
        {
            var layouts = index.Layouts.ToList();
            var position = entry is null ? layouts.Count : layouts.IndexOf(entry);
            if (entry is not null) layouts.RemoveAt(position);
            layouts.Insert(position, new(entry?.Name ?? name, file));
            index = await WriteIndexAsync(index with { Layouts = layouts }, cancellationToken);
        }
        return Catalog(index);
    }, cancellationToken);

    public Task<WindowLayoutCatalog> RenameAsync(string name, string newName, CancellationToken cancellationToken = default) => Locked(async () =>
    {
        newName = WindowLayoutNames.Clean(newName);
        if (WindowLayoutNames.Problem(newName) is { } problem) throw new ArgumentException(problem, nameof(newName));
        var index = await IndexAsync(cancellationToken);
        var entry = Find(index, name) ?? throw new InvalidOperationException($"There is no layout called {name}.");
        if (WindowLayoutNames.IsBuiltIn(entry.Name)) throw new InvalidOperationException($"{entry.Name} is built in and keeps its name.");
        if (Find(index, newName) is { } other && !ReferenceEquals(other, entry)) throw new InvalidOperationException($"There is already a layout called {other.Name}. Choose another name.");
        if (entry.Name == newName) return Catalog(index);
        var layouts = index.Layouts.Select(layout => ReferenceEquals(layout, entry) ? layout with { Name = newName } : layout).ToList();
        return Catalog(await WriteIndexAsync(new(layouts, index.Rules.Renamed(entry.Name, newName)), cancellationToken));
    }, cancellationToken);

    /// <summary>Removes a layout. A rule that named it stops switching.</summary>
    public Task<WindowLayoutCatalog> DeleteAsync(string name, CancellationToken cancellationToken = default) => Locked(async () =>
    {
        var index = await IndexAsync(cancellationToken);
        var entry = Find(index, name) ?? throw new InvalidOperationException($"There is no layout called {name}.");
        if (WindowLayoutNames.IsBuiltIn(entry.Name)) throw new InvalidOperationException($"{entry.Name} is built in and cannot be deleted.");
        var layouts = index.Layouts.Where(layout => !ReferenceEquals(layout, entry)).ToList();
        index = await WriteIndexAsync(new(layouts, index.Rules.Within(layouts.Select(layout => layout.Name).ToArray())), cancellationToken);
        // After the index: a file left behind by a failed delete is never read again, while an index naming a deleted file would be.
        try
        {
            if (entry.File is { } file) File.Delete(Path.Combine(Directory, file));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        return Catalog(index);
    }, cancellationToken);

    /// <summary>Moves a layout to another place in the list; the place is clamped to the list.</summary>
    public Task<WindowLayoutCatalog> MoveAsync(string name, int position, CancellationToken cancellationToken = default) => Locked(async () =>
    {
        var index = await IndexAsync(cancellationToken);
        var entry = Find(index, name) ?? throw new InvalidOperationException($"There is no layout called {name}.");
        var layouts = index.Layouts.ToList();
        var from = layouts.IndexOf(entry);
        position = Math.Clamp(position, 0, layouts.Count - 1);
        if (from == position) return Catalog(index);
        layouts.RemoveAt(from);
        layouts.Insert(position, entry);
        return Catalog(await WriteIndexAsync(index with { Layouts = layouts }, cancellationToken));
    }, cancellationToken);

    /// <summary>Saves the rules; a rule naming a layout that does not exist is turned off.</summary>
    public Task<WindowLayoutCatalog> SaveRulesAsync(WindowLayoutRules rules, CancellationToken cancellationToken = default) => Locked(async () =>
    {
        var index = await IndexAsync(cancellationToken);
        var within = rules.Within(index.Layouts.Select(layout => layout.Name).ToArray());
        return Catalog(within == index.Rules ? index : await WriteIndexAsync(index with { Rules = within }, cancellationToken));
    }, cancellationToken);

    /// <summary>
    /// A file name for a layout: its name in lower-case letters and digits joined by hyphens, numbered when another layout
    /// has it already. Names in other scripts become "layout", "layout-2"…; the index keeps the real name.
    /// </summary>
    public static string FileNameFor(string name, IEnumerable<string> taken)
    {
        var builder = new StringBuilder();
        foreach (var character in name.ToLowerInvariant())
        {
            if (character is >= 'a' and <= 'z' or >= '0' and <= '9') builder.Append(character);
            else if (builder.Length > 0 && builder[^1] != '-') builder.Append('-');
            if (builder.Length >= 40) break;
        }
        var stem = builder.ToString().Trim('-');
        if (stem.Length == 0) stem = "layout";
        var files = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
        var candidate = stem + ".xml";
        for (var number = 2; files.Contains(candidate) || candidate.Equals(IndexFile, StringComparison.OrdinalIgnoreCase); number++) candidate = $"{stem}-{number}.xml";
        return candidate;
    }

    private async Task<T> Locked<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static Entry? Find(Index index, string? name) => index.Layouts.FirstOrDefault(layout => WindowLayoutNames.Same(layout.Name, name));

    private static WindowLayoutCatalog Catalog(Index index) => new(
        [.. index.Layouts.Select(layout => new WindowLayoutInfo(layout.Name, WindowLayoutNames.IsBuiltIn(layout.Name), layout.File is not null))], index.Rules);

    private async Task<Index> IndexAsync(CancellationToken cancellationToken)
    {
        if (_index is not null) return _index;
        Index? read = null;
        var path = Path.Combine(Directory, IndexFile);
        try
        {
            if (File.Exists(path)) read = JsonSerializer.Deserialize<Index>(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false));
        }
        // A damaged index loses the list, not the window: the built-in layouts are back and the files stay on disk.
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException) { }
        return _index = Normalize(read);
    }

    /// <summary>Drops what the program cannot have written (bad names, duplicates, file names that leave the folder) and adds missing built-in layouts.</summary>
    private static Index Normalize(Index? read)
    {
        var layouts = new List<Entry>();
        foreach (var entry in read?.Layouts ?? [])
        {
            if (entry?.Name is not { } raw) continue;
            var name = WindowLayoutNames.Clean(raw);
            if (WindowLayoutNames.Problem(name) is not null || layouts.Any(layout => WindowLayoutNames.Same(layout.Name, name))) continue;
            var builtIn = WindowLayoutNames.BuiltIn.FirstOrDefault(candidate => WindowLayoutNames.Same(candidate, name));
            var file = entry.File is { } candidateFile && IsPlainFileName(candidateFile) && !WindowLayoutNames.Same(name, WindowLayoutNames.Default)
                && !layouts.Any(layout => string.Equals(layout.File, candidateFile, StringComparison.OrdinalIgnoreCase)) ? candidateFile : null;
            if (file is null && builtIn is null) continue;
            layouts.Add(new(builtIn ?? name, file));
        }
        for (var position = 0; position < WindowLayoutNames.BuiltIn.Count; position++)
        {
            var name = WindowLayoutNames.BuiltIn[position];
            if (!layouts.Any(layout => layout.Name == name)) layouts.Insert(Math.Min(position, layouts.Count), new(name, null));
        }
        return new(layouts, (read?.Rules ?? new()).Within(layouts.Select(layout => layout.Name).ToArray()));
    }

    private static bool IsPlainFileName(string file) =>
        file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && file.Length <= 64 && file != IndexFile
        && file.All(character => character is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_' or '.') && !file.StartsWith('.');

    private async Task<Index> WriteIndexAsync(Index index, CancellationToken cancellationToken)
    {
        await AtomicFile.WriteAsync(Path.Combine(Directory, IndexFile), JsonSerializer.SerializeToUtf8Bytes(index, Indented), cancellationToken).ConfigureAwait(false);
        return _index = index;
    }

    private sealed record Entry(string Name, string? File);
    private sealed record Index(IReadOnlyList<Entry> Layouts, WindowLayoutRules Rules);
}
