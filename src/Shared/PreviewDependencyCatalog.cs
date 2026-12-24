using System.IO;
#if !NETFRAMEWORK
using System.Runtime.InteropServices;
#endif
using System.Security.Cryptography;
using System.Text;
#if !NETFRAMEWORK
using System.Text.Json;
#endif
using WpfStudio.Contracts;

namespace WpfStudio.PreviewDependencies;

// Compiled into both sides of the preview transport: discovery and restart
// invalidation must use the same built runtime graph, not compiler references.
internal sealed record PreviewDependencyAsset(string Source, string RelativePath, bool Native);
/// <param name="Assets">The libraries to stage beside the build output.</param>
/// <param name="Inputs">The files whose size and time decide whether the preview process is still current.</param>
/// <param name="SymbolPath">The symbol directories as searched. Their order decides which copy of a library loads, so a change to it replaces the process too.</param>
internal sealed record PreviewDependencyCatalog(IReadOnlyList<PreviewDependencyAsset> Assets, IReadOnlyList<string> Inputs, IReadOnlyList<string>? SymbolPath = null)
{
    public static PreviewDependencyCatalog Read(PreviewRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.AssemblyPath)) return new([], []);
        string assembly = Path.GetFullPath(request.AssemblyPath);
        string output = Path.GetDirectoryName(assembly)!;
        var inputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { assembly };
        if (Directory.Exists(output))
        {
            var pending = new Stack<string>(); pending.Push(output);
            while (pending.TryPop(out var directory))
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("A preview dependency directory is a filesystem link. Copy it into the build output first.");
                foreach (string file in Directory.EnumerateFiles(directory))
                {
                    if (!PreviewOutputFiles.IsWatched(file)) continue;
                    if (inputs.Count >= 20_000) throw new IOException("The preview output exceeds 20,000 files. Use a project-specific output folder.");
                    inputs.Add(file);
                }
                foreach (string child in Directory.EnumerateDirectories(directory))
                    if (!PreviewOutputFiles.IsLeftBehind(child)) pending.Push(child);
            }
        }
        string depsPath = Path.ChangeExtension(assembly, ".deps.json");
        inputs.Add(depsPath);
        var selected = new Dictionary<string, (PreviewDependencyAsset Asset, int Rank)>(StringComparer.OrdinalIgnoreCase);
#if !NETFRAMEWORK
        using (var deps = ReadJson(depsPath))
            if (deps is not null) AddPackageAssets(request, deps, depsPath, output, selected, inputs);
#endif
        AddReferences(request.References, output, selected);
        foreach (var item in selected.Values) inputs.Add(item.Asset.Source);
        // A rebuilt or newly added assembly in a HintPath folder must restart the preview like an output change. One the build has
        // too is taken from there, so the folder's copy changes nothing.
        foreach (string directory in SearchDirectories(request))
            foreach (string file in Directory.EnumerateFiles(directory, "*.dll").Take(2_000))
                if (!inputs.Contains(Path.Combine(output, Path.GetFileName(file)))) inputs.Add(file);
        // So must one in a symbol directory, which the host may have loaded from, or will find there now.
        var symbols = SymbolDirectories(request);
        foreach (string directory in symbols)
            foreach (string file in Libraries(directory).Concat(Satellites(directory))) inputs.Add(file);
        return new(selected.Values.Select(item => item.Asset).ToArray(), inputs.ToArray(), symbols);
    }

    /// <summary>Existing local folders MSBuild resolved HintPath references from; the host searches them for late loads.</summary>
    public static IReadOnlyList<string> SearchDirectories(PreviewRequest request) => SearchDirectories(request.References);

    public static IReadOnlyList<string> SearchDirectories(PreviewReferenceSet? references) =>
        (references?.SearchDirectories ?? []).Where(IsLocalAbsolute).Select(Path.GetFullPath).Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(64).ToArray();

    /// <summary>
    /// Existing local folders from Settings › Symbol directories, in the user's order, without those a HintPath already
    /// names. The host searches them last, for an assembly nothing of the project's own provides.
    /// </summary>
    public static IReadOnlyList<string> SymbolDirectories(PreviewRequest request)
    {
        if (request.SymbolDirectories is not { Count: > 0 } listed) return [];
        var seen = new HashSet<string>(SearchDirectories(request), StringComparer.OrdinalIgnoreCase);
        var directories = new List<string>();
        foreach (string? entry in listed)
        {
            if (directories.Count == 32) break;
            if (TryLocalDirectory(entry, out string directory) && seen.Add(directory) && Directory.Exists(directory)) directories.Add(directory);
        }
        return directories;
    }

    /// <summary>The DLLs directly in a folder, as far as they are counted. None for a folder that cannot be read: a setting must not stop every preview.</summary>
    public static IReadOnlyList<string> Libraries(string directory)
    {
        try { return Directory.EnumerateFiles(directory, "*.dll").Take(2_000).ToArray(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>
    /// The satellite resource assemblies in a folder's culture subfolders, which the host takes from there along with
    /// the library they belong to. Only subfolders named like a culture are read, so a folder of installed products is not walked.
    /// </summary>
    public static IReadOnlyList<string> Satellites(string directory)
    {
        try
        {
            return Directory.EnumerateDirectories(directory).Where(folder => IsCultureName(Path.GetFileName(folder))).Take(256)
                .SelectMany(folder => Directory.EnumerateFiles(folder, "*.resources.dll").Take(2_000)).Take(4_000).ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return []; }
    }

    // "fr", "pt-BR", "zh-Hans", "sr-Cyrl-RS", "es-419": a language of two or three letters, then subtags.
    private static bool IsCultureName(string name)
    {
        int language = name.IndexOf('-') is var dash and >= 0 ? dash : name.Length;
        return language is 2 or 3 && name.Length <= 24 && name.Take(language).All(char.IsLetter) && name.All(character => char.IsLetterOrDigit(character) || character == '-');
    }

    // The settings file can be edited by hand, and .NET Framework throws for characters .NET accepts in a path.
    private static bool TryLocalDirectory(string? path, out string directory)
    {
        directory = "";
        if (string.IsNullOrWhiteSpace(path) || !IsLocalAbsolute(path!)) return false;
        try { directory = Path.GetFullPath(path!); }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        // Without the separator a drive's root would name the drive's current folder instead.
        if (directory.Length > Path.GetPathRoot(directory)!.Length) directory = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return true;
    }

    // Network shares are refused like the preview assembly itself; copy such libraries into a local folder.
    private static bool IsLocalAbsolute(string path) => Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith("//", StringComparison.Ordinal);

    // MSBuild-resolved references that the build did not copy (Private=false, or found beside a HintPath) are staged
    // at their output location. Output files and the build's package assets take precedence.
    private static void AddReferences(PreviewReferenceSet? references, string output, Dictionary<string, (PreviewDependencyAsset Asset, int Rank)> selected)
    {
        foreach (var reference in references?.Assemblies ?? [])
        {
            if (!IsLocalAbsolute(reference.Path)) continue;
            string relative = reference.RelativePath.Replace('\\', '/');
            string key = "managed/" + relative;
            if (selected.ContainsKey(key) || File.Exists(Within(output, relative))) continue;
            selected[key] = (new(Path.GetFullPath(reference.Path), relative, false), 2000);
            if (selected.Count > 8192) throw new InvalidDataException("The preview runtime dependency graph exceeds 8,192 assets.");
        }
    }

#if !NETFRAMEWORK
    // The package folders the last restore file read named. Every render of a live preview reads the catalog, and the restore file,
    // often megabytes, was parsed whole each time for this one list; it changes only when the project is restored.
    // A reference, so that renders on different threads read and replace it whole.
    private sealed record RestoredFolders(string Path, long Length, long WrittenTicks, string[] Folders);
    private static RestoredFolders? _packageFolders;
    private static string[] PackageFolders(string assetsPath)
    {
        var file = new FileInfo(assetsPath);
        if (!file.Exists) return [];
        if (_packageFolders is { } known && known.Length == file.Length && known.WrittenTicks == file.LastWriteTimeUtc.Ticks
            && string.Equals(known.Path, file.FullName, StringComparison.OrdinalIgnoreCase)) return known.Folders;
        using var restore = ReadJson(assetsPath);
        var folders = restore?.RootElement.TryGetProperty("packageFolders", out var listed) == true
            ? listed.EnumerateObject().Select(folder => Path.GetFullPath(folder.Name)).ToArray() : [];
        // Not remembered when it could not be read: the next render tries again.
        if (restore is not null) _packageFolders = new(file.FullName, file.Length, file.LastWriteTimeUtc.Ticks, folders);
        return folders;
    }

    private static void AddPackageAssets(PreviewRequest request, JsonDocument deps, string depsPath, string output, Dictionary<string, (PreviewDependencyAsset Asset, int Rank)> selected, HashSet<string> inputs)
    {
        string? assetsPath = request.ProjectAssetsPath ?? (request.ProjectDirectory is null ? null : Path.Combine(request.ProjectDirectory, "obj", "project.assets.json"));
        if (assetsPath is not null) inputs.Add(Path.GetFullPath(assetsPath));
        var packageFolders = assetsPath is null ? [] : PackageFolders(assetsPath);
        if (packageFolders.Length == 0)
            packageFolders = [Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } custom
                ? Path.GetFullPath(custom) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages")];
        var root = deps.RootElement;
        if (!root.TryGetProperty("runtimeTarget", out var runtime) || !runtime.TryGetProperty("name", out var targetName)
            || !root.TryGetProperty("targets", out var targets) || !targets.TryGetProperty(targetName.GetString()!, out var target)
            || !root.TryGetProperty("libraries", out var libraries))
            throw new InvalidDataException($"The preview dependency manifest '{depsPath}' has no runtime target. Rebuild the selected project.");
        var rids = new List<string> { RuntimeInformation.RuntimeIdentifier };
        if (root.TryGetProperty("runtimes", out var graph))
            for (int i = 0; i < rids.Count && i < 64; i++)
                if (graph.TryGetProperty(rids[i], out var imports))
                    foreach (var rid in imports.EnumerateArray().Select(item => item.GetString()).OfType<string>())
                        if (!rids.Contains(rid, StringComparer.Ordinal)) rids.Add(rid);
        foreach (string rid in new[] { "win-" + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(), "win", "any" })
            if (!rids.Contains(rid, StringComparer.Ordinal)) rids.Add(rid);
        foreach (var library in target.EnumerateObject())
        {
            if (!libraries.TryGetProperty(library.Name, out var description)
                || !description.TryGetProperty("type", out var type) || type.GetString() != "package"
                || !description.TryGetProperty("path", out var packagePath)) continue;
            foreach (string group in new[] { "runtime", "resources", "native", "runtimeTargets" })
            {
                if (!library.Value.TryGetProperty(group, out var entries)) continue;
                foreach (var entry in entries.EnumerateObject())
                {
                    if (Path.GetFileName(entry.Name) == "_._") continue;
                    bool native = group == "native";
                    int rank = 1000;
                    if (group == "runtimeTargets")
                    {
                        if (!entry.Value.TryGetProperty("rid", out var rid) || (rank = rids.IndexOf(rid.GetString()!)) < 0) continue;
                        native = entry.Value.TryGetProperty("assetType", out var kind) && kind.GetString() == "native";
                    }
                    string relative = native ? entry.Name : group == "resources" && entry.Value.TryGetProperty("locale", out var locale)
                        ? locale.GetString() + "/" + Path.GetFileName(entry.Name) : Path.GetFileName(entry.Name);
                    string key = (native ? "native/" : "managed/") + (native ? Path.GetFileName(entry.Name) : relative);
                    if (selected.TryGetValue(key, out var previous) && previous.Rank < rank) continue;
                    string local = Within(output, relative);
                    string[] candidates = packageFolders.Select(folder => Within(Within(folder, packagePath.GetString()!), entry.Name)).ToArray();
                    // Built copy-local artifacts win over the package cache. Never
                    // substitute a different package version or a ref/ assembly.
                    string source = File.Exists(local) ? local : candidates.FirstOrDefault(File.Exists) ?? candidates[0];
                    if (selected.TryGetValue(key, out previous) && previous.Rank == rank && previous.Asset.Source != source)
                        throw new InvalidDataException($"Conflicting runtime assets for '{key}' in '{depsPath}'. Rebuild the selected project.");
                    selected[key] = (new(source, relative, native), rank);
                    if (selected.Count > 8192) throw new InvalidDataException("The preview runtime dependency graph exceeds 8,192 assets.");
                }
            }
        }
    }
#endif

    public string Fingerprint()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string path in Inputs.Order(StringComparer.OrdinalIgnoreCase))
        {
            var file = new FileInfo(path);
            hash.AppendData(Encoding.UTF8.GetBytes(path + "\0" + (file.Exists ? $"{file.Length}:{file.LastWriteTimeUtc.Ticks}" : "missing") + "\n"));
        }
        // In their own order, unlike the inputs: moving a folder up changes which copy of a library is found first.
        foreach (string directory in SymbolPath ?? []) hash.AppendData(Encoding.UTF8.GetBytes("symbols\0" + directory + "\n"));
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    internal static string Within(string directory, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Split('/', '\\').Any(part => part is "." or ".." || part.Contains(':')))
            throw new InvalidDataException("The preview dependency manifest contains an invalid relative asset path.");
        string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("A preview dependency escapes its package directory.");
        return path;
    }
#if !NETFRAMEWORK
    private static JsonDocument? ReadJson(string path)
    {
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 16 * 1024 * 1024) throw new InvalidDataException($"Preview dependency metadata exceeds 16 MiB: {path}");
        using var stream = File.OpenRead(path);
        return JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 64 });
    }
#endif
}

/// <summary>
/// Which files of a build output a preview has to do with. A program run from its output folder writes there too, and a log line
/// must neither replace the preview's process nor keep it from starting. Any file not known to be of that kind counts.
/// </summary>
internal static class PreviewOutputFiles
{
    private static readonly HashSet<string> Diagnostic = new([".log", ".tmp", ".dmp", ".mdmp", ".etl", ".nettrace", ".binlog"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Database = new([".db", ".db3", ".sqlite", ".sqlite3", ".mdf", ".ldf", ".db-wal", ".db-shm", ".db-journal",
        ".sqlite-wal", ".sqlite-shm", ".sqlite-journal"], StringComparer.OrdinalIgnoreCase);

    /// <summary>A file or folder a running program leaves in its output and no view reads: a log, a dump, or a WebView2 profile, whose files stay locked while it runs.</summary>
    public static bool IsLeftBehind(string path)
    {
        string extension = Path.GetExtension(path);
        return Diagnostic.Contains(extension) || extension.Equals(".WebView2", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".txt", StringComparison.OrdinalIgnoreCase) && IsLogName(Path.GetFileNameWithoutExtension(path));
    }

    /// <summary>
    /// Whether a change to the file means that the preview no longer shows the build. Symbols and documentation change with
    /// their library, which is watched itself, and a database or a folder of logs is the program's own to write.
    /// </summary>
    public static bool IsWatched(string path)
    {
        string extension = Path.GetExtension(path);
        if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) || extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)) return true;
        if (IsLeftBehind(path) || Path.GetFileName(Path.GetDirectoryName(path)) is { } folder
            && (folder.Equals("logs", StringComparison.OrdinalIgnoreCase) || folder.Equals("log", StringComparison.OrdinalIgnoreCase))) return false;
        return !extension.Equals(".pdb", StringComparison.OrdinalIgnoreCase) && !Database.Contains(extension)
            && !(extension.Equals(".xml", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.ChangeExtension(path, ".dll")));
    }

    // "log.txt", "app.log.txt", "log-20261224.txt" and "errorlog.txt", but not "logo.txt" or "catalog.txt".
    private static bool IsLogName(string name)
    {
        int index = name.IndexOf("log", StringComparison.OrdinalIgnoreCase);
        if (index < 0) return false;
        bool begins = index == 0 || !char.IsLetter(name[index - 1]);
        bool ends = index + 3 == name.Length || !char.IsLetter(name[index + 3]);
        return begins && ends || name.Equals("errorlog", StringComparison.OrdinalIgnoreCase);
    }
}
