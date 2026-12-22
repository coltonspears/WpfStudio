using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WpfStudio.Core;

namespace WpfStudio.Workspace.Decompilation;

/// <summary>
/// What is kept beside a decompiled file: where it came from, the project whose references it was reached through, and where
/// its declarations and the types and members it uses are, so that Go to definition continues from it without decompiling again.
/// </summary>
internal sealed record DecompiledFileIndex(int Format, string AssemblyPath, string AssemblyName, string Version, string TypeName, bool BodiesAvailable,
    string? ProjectPath, Dictionary<string, int> Declarations, List<DecompiledSymbol> Symbols, List<int> References);

/// <summary>For the shell, which opens decompiled files: navigation inside one goes through the worker's record of its names.</summary>
public static class DecompiledSources
{
    /// <summary>Whether a path is a file of this installation's cache of decompiled types.</summary>
    public static bool IsDecompiled(string path) => new DecompiledSourceCache(DecompiledSourceCache.DefaultRoot).Contains(path);
}

/// <summary>A decompiled file in the cache, and its index.</summary>
internal sealed record DecompiledFile(string Path, string Text, DecompiledFileIndex Index)
{
    /// <summary>The offset of a declaration's name: the member's, else its type's, else the top of the code.</summary>
    public int OffsetOf(string? memberId) =>
        memberId is not null && (Index.Declarations.TryGetValue(memberId, out var member) || Index.Declarations.TryGetValue(WithoutReturnType(memberId), out member)) ? member
        : Index.Declarations.TryGetValue("T:" + Index.TypeName.Replace('+', '.'), out var type) ? type
        : 0;

    /// <summary>
    /// Roslyn may end a method's id with its return type after a tilde, which the decompiler writes only for conversion operators,
    /// whose overloads differ by it alone.
    /// </summary>
    internal static string WithoutReturnType(string id) =>
        id.StartsWith("M:", StringComparison.Ordinal) && id.LastIndexOf('~') is var tilde and > 0 && !id.Contains(".op_Implicit", StringComparison.Ordinal)
            && !id.Contains(".op_Explicit", StringComparison.Ordinal) ? id[..tilde] : id;
}

/// <summary>
/// Decompiled types as files on disk, under <c>decompiled/&lt;assembly&gt;/&lt;version&gt;-&lt;module id&gt;/&lt;Namespace.Type&gt;/</c>. The module id
/// (MVID) changes with every build of an assembly, so a file is never used for an assembly it was not made from. Files are
/// written whole and moved into place, marked read-only, and reused; past <see cref="Capacity"/> the least recently used go.
/// </summary>
internal sealed class DecompiledSourceCache(string root)
{
    private const int Format = 1;
    private const string IndexName = "index.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private int _decompilations;

    public string Root { get; } = Path.GetFullPath(root);
    /// <summary>Bytes the cache may hold before the least recently used files are deleted.</summary>
    public long Capacity { get; set; } = 256L * 1024 * 1024;
    /// <summary>How many types this cache has decompiled, rather than found already decompiled.</summary>
    public int Decompilations => Volatile.Read(ref _decompilations);
    /// <summary>For tests: called after decompiling and before the file is written.</summary>
    internal Action? BeforeWrite { get; set; }

    /// <summary>
    /// The cache of this installation. It sits in a <c>WpfStudio/GeneratedSources</c> folder of the data folder because the editor
    /// opens every file under such a folder read-only, refusing edits and saves, as it does generated source snapshots.
    /// </summary>
    public static string DefaultRoot
    {
        get
        {
            if (Environment.GetEnvironmentVariable("WPFSTUDIO_DECOMPILED_SOURCES") is { Length: > 0 } custom) return Path.GetFullPath(custom);
            var data = AppPaths.DataDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!Path.GetFileName(data).Equals("WpfStudio", StringComparison.OrdinalIgnoreCase)) data = Path.Combine(data, "WpfStudio");
            return Path.Combine(data, "GeneratedSources", "decompiled");
        }
    }

    public bool Contains(string path) => Path.GetFullPath(path).StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>The file a type of an assembly is decompiled to, whether or not it exists yet.</summary>
    public string PathFor(DecompilationSource source)
    {
        var name = source.TypeName;
        var simple = name[(name.LastIndexOf('.') + 1)..];
        int tick = simple.IndexOf('`');
        if (tick >= 0) simple = simple[..tick];
        // Kept short enough for Windows' path limit: a long name keeps its start and a hash of the rest.
        var folder = name.Length <= 80 ? name : name[..60] + "~" + Hash(name)[..12];
        return Path.Combine(Root, Safe(source.AssemblyName), $"{source.Version}-{source.Mvid:N}", Safe(folder), Safe(simple) + " [decompiled].cs");
    }

    /// <summary>The cached file, if it was written completely, marked as used now.</summary>
    public DecompiledFile? TryGet(DecompilationSource source) => TryRead(PathFor(source), touch: true);

    /// <summary>A decompiled file found by its path, as when Go to definition starts inside one.</summary>
    public DecompiledFile? TryRead(string path, bool touch = false)
    {
        path = Path.GetFullPath(path);
        if (!Contains(path) || Path.GetDirectoryName(path) is not { } folder) return null;
        try
        {
            if (!File.Exists(path)) return null;
            var index = JsonSerializer.Deserialize<DecompiledFileIndex>(File.ReadAllText(Path.Combine(folder, IndexName)), Json);
            if (index is not { Format: Format }) return null;
            var text = File.ReadAllText(path);
            if (touch) Touch(path);
            return new(path, text, index);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    // File systems mounted without access times still take one set explicitly. Failing to only makes the file look older.
    private static void Touch(string path)
    {
        try
        {
            File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Remembers the project a file was last reached from, which Go to definition inside it resolves against.</summary>
    public void SetProject(DecompiledFile file, string? projectPath)
    {
        if (projectPath is null || string.Equals(file.Index.ProjectPath, projectPath, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            WriteAtomically(Path.Combine(Path.GetDirectoryName(file.Path)!, IndexName), JsonSerializer.Serialize(file.Index with { ProjectPath = projectPath }, Json), readOnly: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { } // The project is a hint; the file is still right.
    }

    /// <summary>The cached file, decompiling and writing it first when there is none. Cancelling leaves nothing half-written behind.</summary>
    public async Task<DecompiledFile> GetOrCreateAsync(DecompilationSource source, string? projectPath, IEnumerable<string> searchDirectories, CancellationToken cancellationToken)
    {
        if (TryGet(source) is { } cached)
        {
            SetProject(cached, projectPath);
            return cached;
        }
        var directories = searchDirectories.ToArray();
        var decompiled = await Task.Run(() => TypeDecompiler.Decompile(source, directories, cancellationToken), cancellationToken).ConfigureAwait(false);
        Interlocked.Increment(ref _decompilations);
        BeforeWrite?.Invoke();
        cancellationToken.ThrowIfCancellationRequested();
        var header = Header(source);
        var index = new DecompiledFileIndex(Format, source.AssemblyPath, source.AssemblyName, source.Version.ToString(), source.TypeName, source.BodiesAvailable, projectPath,
            decompiled.Declarations.ToDictionary(pair => pair.Key, pair => pair.Value + header.Length, StringComparer.Ordinal), [.. decompiled.Symbols],
            [.. decompiled.References.Select((value, i) => i % 3 == 0 ? value + header.Length : value)]);
        var path = PathFor(source);
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        var text = header + decompiled.Text;
        // The index first: a file without one is taken as not cached, so the file itself is what completes the entry.
        WriteAtomically(Path.Combine(folder, IndexName), JsonSerializer.Serialize(index, Json), readOnly: false);
        WriteAtomically(path, text, readOnly: true);
        Trim(folder);
        return new(path, text, index);
    }

    /// <summary>The comment the file starts with: what it is, where it came from, and that it is not the original source.</summary>
    internal static string Header(DecompilationSource source)
    {
        var header = new StringBuilder()
            .Append("// ").Append(source.AssemblyName).Append(", Version=").Append(source.Version).Append('\n')
            .Append("// ").Append(source.AssemblyPath).Append('\n')
            .Append("// Decompiled with ICSharpCode.Decompiler. This file is read-only and may differ from the original source.\n");
        if (!source.BodiesAvailable)
            header.Append("// Only a reference assembly was found for ").Append(source.AssemblyName).Append(", so method bodies are not available.\n");
        return header.Append('\n').ToString();
    }

    private static void WriteAtomically(string path, string content, bool readOnly)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content, new UTF8Encoding(false));
            if (readOnly) File.SetAttributes(temporary, File.GetAttributes(temporary) | FileAttributes.ReadOnly);
            // A read-only file cannot be replaced on Windows. One written by another worker at the same moment is just as good.
            if (File.Exists(path)) File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporary))
                {
                    File.SetAttributes(temporary, FileAttributes.Normal);
                    File.Delete(temporary);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Deletes the least recently used types until the cache is under its capacity again, keeping <paramref name="keep"/>.</summary>
    internal void Trim(string? keep = null)
    {
        try
        {
            var entries = Directory.EnumerateFiles(Root, "*.cs", SearchOption.AllDirectories)
                .Select(file => new FileInfo(file))
                .Where(file => file.DirectoryName is not null)
                .Select(file => (Folder: file.DirectoryName!, Used: file.LastAccessTimeUtc, Size: new DirectoryInfo(file.DirectoryName!).EnumerateFiles().Sum(item => item.Length)))
                .DistinctBy(entry => entry.Folder, StringComparer.OrdinalIgnoreCase)
                .OrderBy(entry => entry.Used).ToList();
            long total = entries.Sum(entry => entry.Size);
            foreach (var (folder, _, size) in entries)
            {
                if (total <= Capacity) break;
                if (keep is not null && folder.Equals(keep, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    foreach (var file in Directory.EnumerateFiles(folder)) File.SetAttributes(file, FileAttributes.Normal);
                    Directory.Delete(folder, recursive: true);
                    total -= size;
                    // The assembly's folders go with their last type.
                    for (var parent = Path.GetDirectoryName(folder); parent is not null && Contains(parent) && !Directory.EnumerateFileSystemEntries(parent).Any(); parent = Path.GetDirectoryName(parent))
                        Directory.Delete(parent);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { } // In use by another worker: next time.
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private static string Safe(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string([.. name.Select(c => invalid.Contains(c) || c is '<' or '>' or ':' or '"' or '|' or '?' or '*' ? '_' : c)]);
        return safe.Trim('.', ' ') is { Length: > 0 } trimmed ? trimmed : "_";
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
