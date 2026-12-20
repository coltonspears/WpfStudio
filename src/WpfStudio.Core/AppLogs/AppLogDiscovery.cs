using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Core.AppLogs;

/// <summary>What finding a project's logs needs to know about it.</summary>
/// <param name="OutputFolder">Where its last build put the program (bin/Debug/net10.0-windows); null searches bin/&lt;configuration&gt;/* under the project.</param>
/// <param name="LocalAppData">%LOCALAPPDATA%; null for this machine's. Tests point it at a folder of their own.</param>
/// <param name="AppData">%APPDATA%; null for this machine's.</param>
public sealed record AppLogProjectInfo(string ProjectPath, string AssemblyName, string? OutputFolder, string Configuration = "Debug", string? LocalAppData = null, string? AppData = null);

/// <summary>A log file as a list shows it.</summary>
public sealed record AppLogFile(string Path, long Size, DateTimeOffset LastWrite);

/// <summary>
/// One log file, or the files of one rolling set (<c>app-20241218.log</c>, <c>app-20241217.log</c>; <c>app.log</c>, <c>app.log.1</c>), newest first.
/// </summary>
/// <param name="Name">The file's name, or the set's with <c>*</c> where the date or number goes.</param>
/// <param name="Origin">Where the search found it: the build output, a logs folder, a Serilog or NLog setting, the app's data folder.</param>
public sealed record AppLogSet(string Name, string Folder, IReadOnlyList<AppLogFile> Files, string Origin)
{
    public AppLogFile Newest => Files[0];
    public long Size => Files.Sum(file => file.Size);
    public bool IsRolling => Files.Count > 1 || Name.Contains('*');
}

/// <param name="Searched">The folders the search looked in, for a person wondering why a file is missing.</param>
/// <param name="Truncated">A limit stopped the search before it had looked everywhere.</param>
public sealed record AppLogDiscoveryResult(IReadOnlyList<AppLogSet> Sets, IReadOnlyList<string> Searched, bool Truncated);

/// <summary>
/// Finds the log files of a project's app: in its build output and the logs folders under it, where its appsettings*.json tells Serilog
/// to write, where its NLog.config tells NLog to write, and in %LOCALAPPDATA% and %APPDATA% folders named after it. Bounded in depth,
/// folders and files, so a huge folder never stalls it.
/// </summary>
public static partial class AppLogDiscovery
{
    public const int MaxDepth = 3, MaxFolders = 200, MaxFiles = 2000, MaxSniffs = 100, MaxSets = 100;
    private const int SniffBytes = 4096;

    private static readonly string[] LogExtensions = [".log", ".clef", ".jsonl", ".ndjson"];
    private static readonly string[] MaybeExtensions = [".txt", ".json"];
    private static readonly string[] LogFolderNames = ["logs", "log", "Logs", "Log"];

    /// <summary>The project's log files and rolling sets: those written since <paramref name="runStarted"/> first, then the most recently written.</summary>
    public static AppLogDiscoveryResult Find(AppLogProjectInfo project, DateTimeOffset? runStarted = null, CancellationToken cancellationToken = default)
    {
        var search = new Search(cancellationToken);
        string projectFolder = Path.GetDirectoryName(Path.GetFullPath(project.ProjectPath)) ?? "";
        var outputs = OutputFolders(project, projectFolder);
        foreach (string output in outputs)
        {
            search.Folder(output, "build output", depth: 0);
            foreach (string name in LogFolderNames) search.Folder(Path.Combine(output, name), "logs folder", MaxDepth);
        }
        string baseFolder = outputs.FirstOrDefault() ?? projectFolder;
        foreach (string folder in new[] { projectFolder }.Concat(outputs).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (string settings in SafeFiles(folder, "appsettings*.json"))
                foreach (string path in SerilogPaths(settings)) search.Pattern(Resolve(path, baseFolder, project), "Serilog in " + Path.GetFileName(settings));
            foreach (string name in new[] { "NLog.config", "nlog.config" })
            {
                string config = Path.Combine(folder, name);
                if (!File.Exists(config)) continue;
                foreach (string path in NLogPaths(config, baseFolder, project)) search.Pattern(path, "NLog.config");
            }
        }
        string product = ReadProduct(project.ProjectPath) ?? project.AssemblyName;
        string? company = ReadProperty(project.ProjectPath, "Company");
        var names = new[] { project.AssemblyName, product }.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var (root, label) in new[] { (project.LocalAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "%LOCALAPPDATA%"),
                     (project.AppData ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "%APPDATA%") })
        {
            if (string.IsNullOrEmpty(root)) continue;
            foreach (string name in names)
            {
                search.Folder(Path.Combine(root, name), label, MaxDepth);
                if (company is { Length: > 0 } && !company.Equals(name, StringComparison.OrdinalIgnoreCase)) search.Folder(Path.Combine(root, company, name), label, MaxDepth);
            }
        }
        return new(Sets(search.Found, runStarted), search.Searched, search.Truncated);
    }

    /// <summary>
    /// The build output folders: the one given when it exists, else the folders under bin/&lt;configuration&gt; that hold a build
    /// (bin/Debug/net8.0 for an SDK project, bin/Debug itself for a classic one), else every folder there.
    /// </summary>
    private static IReadOnlyList<string> OutputFolders(AppLogProjectInfo project, string projectFolder)
    {
        if (project.OutputFolder is { Length: > 0 } output && Directory.Exists(output)) return [Path.GetFullPath(output)];
        string bin = Path.Combine(projectFolder, "bin", project.Configuration);
        if (!Directory.Exists(bin)) return [];
        try
        {
            var folders = Directory.GetDirectories(bin).Take(10).ToList();
            var built = folders.Prepend(bin).Where(HoldsBuild).ToList();
            return built.Count > 0 ? built : folders.Count > 0 ? folders : [bin];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool HoldsBuild(string folder) =>
        Directory.EnumerateFiles(folder, "*.dll").Any() || Directory.EnumerateFiles(folder, "*.exe").Any();

    /// <summary>A path from a setting: environment variables expanded, relative to the app's folder.</summary>
    private static string Resolve(string path, string baseFolder, AppLogProjectInfo project)
    {
        path = ExpandFolders(path, project);
        try
        {
            return Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(baseFolder, path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Path.Combine(baseFolder, Path.GetFileName(path));
        }
    }

    private static string ExpandFolders(string path, AppLogProjectInfo project)
    {
        if (project.LocalAppData is { } local) path = path.Replace("%LOCALAPPDATA%", local, StringComparison.OrdinalIgnoreCase);
        if (project.AppData is { } roaming) path = path.Replace("%APPDATA%", roaming, StringComparison.OrdinalIgnoreCase);
        return Environment.ExpandEnvironmentVariables(path);
    }

    /// <summary>
    /// The <c>path</c> of every Serilog File sink in an appsettings file, including sinks wrapped by Async. Serilog rolls
    /// <c>logs/app-.txt</c> into <c>logs/app-20241218.txt</c>, so the date goes before the extension; the old <c>{Date}</c> token does the same.
    /// </summary>
    internal static IReadOnlyList<string> SerilogPaths(string settingsFile)
    {
        var paths = new List<string>();
        try
        {
            using var stream = File.OpenRead(settingsFile);
            if (stream.Length > 1024 * 1024) return paths;
            using var document = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (Property(document.RootElement, "Serilog") is { } serilog && Property(serilog, "WriteTo") is { } writeTo) Sinks(writeTo, paths, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return paths;
    }

    private static void Sinks(JsonElement sinks, List<string> paths, int depth)
    {
        if (depth > 3) return;
        IEnumerable<JsonElement> items = sinks.ValueKind switch
        {
            JsonValueKind.Array => sinks.EnumerateArray(),
            // Configuration binding also accepts "WriteTo": { "0": { … }, "File": { … } }.
            JsonValueKind.Object => sinks.EnumerateObject().Select(property => property.Value),
            _ => [],
        };
        foreach (var sink in items)
        {
            if (sink.ValueKind != JsonValueKind.Object || Property(sink, "Args") is not { ValueKind: JsonValueKind.Object } args) continue;
            if ((Property(args, "path") ?? Property(args, "pathFormat")) is { ValueKind: JsonValueKind.String } path && path.GetString() is { Length: > 0 } text)
                paths.Add(text.Replace("{Date}", "", StringComparison.Ordinal).Replace("{Hour}", "", StringComparison.Ordinal).Replace("{HalfHour}", "", StringComparison.Ordinal));
            if (Property(args, "configure") is { } wrapped) Sinks(wrapped, paths, depth + 1);
        }
    }

    private static JsonElement? Property(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in element.EnumerateObject()) if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return property.Value;
        return null;
    }

    /// <summary>
    /// The <c>fileName</c> and <c>archiveFileName</c> of NLog's targets, with the layout renderers that name folders resolved and
    /// the rest (dates, levels, loggers) turned into <c>*</c>.
    /// </summary>
    internal static IReadOnlyList<string> NLogPaths(string configFile, string baseFolder, AppLogProjectInfo project)
    {
        var paths = new List<string>();
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4 * 1024 * 1024 };
            using var reader = XmlReader.Create(configFile, settings);
            var document = XDocument.Load(reader);
            foreach (var element in document.Descendants())
                foreach (var attribute in element.Attributes().Where(a => a.Name.LocalName is "fileName" or "archiveFileName"))
                {
                    string layout = Layout().Replace(attribute.Value, match => match.Groups["name"].Value.ToLowerInvariant() switch
                    {
                        "basedir" => baseFolder,
                        "tempdir" => Path.GetTempPath(),
                        "specialfolder" => SpecialFolder(match.Value, project) ?? "*",
                        _ => "*",
                    });
                    paths.Add(Resolve(layout.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar), baseFolder, project));
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException) { }
        return paths;
    }

    private static string? SpecialFolder(string renderer, AppLogProjectInfo project)
    {
        if (renderer.Contains("LocalApplicationData", StringComparison.OrdinalIgnoreCase))
            return project.LocalAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (renderer.Contains("CommonApplicationData", StringComparison.OrdinalIgnoreCase)) return Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (renderer.Contains("ApplicationData", StringComparison.OrdinalIgnoreCase)) return project.AppData ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return null;
    }

    [GeneratedRegex(@"\$\{(?<name>[A-Za-z\-]+)[^}]*\}", RegexOptions.CultureInvariant)]
    private static partial Regex Layout();

    private static string? ReadProduct(string projectPath) => ReadProperty(projectPath, "Product");

    /// <summary>A plain property of the project file, such as &lt;Product&gt;; null when it is missing or written with markup.</summary>
    private static string? ReadProperty(string projectPath, string name)
    {
        try
        {
            var info = new FileInfo(projectPath);
            if (!info.Exists || info.Length > 1024 * 1024) return null;
            var match = Regex.Match(File.ReadAllText(projectPath), $@"<{name}>\s*([^<$]+?)\s*</{name}>", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            return match.Success && match.Groups[1].Value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 ? match.Groups[1].Value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static IEnumerable<string> SafeFiles(string folder, string pattern)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.GetFiles(folder, pattern).Take(20).ToArray() : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Files grouped into rolling sets, newest file first in each, sets in the order the list shows them.</summary>
    private static IReadOnlyList<AppLogSet> Sets(IReadOnlyList<(AppLogFile File, string Origin)> found, DateTimeOffset? runStarted)
    {
        var sets = found.GroupBy(item => (Folder: Path.GetDirectoryName(item.File.Path) ?? "", Key: SetKey(Path.GetFileName(item.File.Path))),
                (key, items) => (key, items: items.ToList()))
            .Select(group => new AppLogSet(group.items.Count == 1 && !Rolled(Path.GetFileName(group.items[0].File.Path)) ? Path.GetFileName(group.items[0].File.Path) : group.key.Key,
                group.key.Folder, [.. group.items.Select(item => item.File).OrderByDescending(file => file.LastWrite).ThenBy(file => file.Path, StringComparer.OrdinalIgnoreCase)],
                group.items[0].Origin));
        return [.. sets.OrderByDescending(set => runStarted is { } started && set.Newest.LastWrite >= started).ThenByDescending(set => set.Newest.LastWrite).Take(MaxSets)];
    }

    /// <summary>
    /// The name a rolling set shares: <c>app-20241218.log</c> and <c>app-20241217_001.log</c> are <c>app-*.log</c>; <c>app.log.1</c> is <c>app.log</c>;
    /// <c>app_001.log</c> is <c>app_*.log</c>. A name with nothing rolled in it is its own key.
    /// </summary>
    public static string SetKey(string fileName)
    {
        var numbered = NumberedCopy().Match(fileName);
        if (numbered.Success) return numbered.Groups["base"].Value;
        string extension = Path.GetExtension(fileName), stem = Path.GetFileNameWithoutExtension(fileName);
        var rolled = RolledStem().Match(stem);
        return rolled.Success ? rolled.Groups["base"].Value + "*" + extension : fileName;
    }

    private static bool Rolled(string fileName) => SetKey(fileName) != fileName;

    [GeneratedRegex(@"^(?<base>.+\.(?:log|txt|clef|json|jsonl))\.\d{1,5}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NumberedCopy();

    [GeneratedRegex(@"^(?<base>.*?)(?:\d{4}[-_.]?\d{2}[-_.]?\d{2}(?:[-_T]?\d{2,6})?(?:[-_.]\d{1,5})?|(?<=[-_.])\d{1,5})$", RegexOptions.CultureInvariant)]
    private static partial Regex RolledStem();

    /// <summary>Whether a file's name says it is a log, or its first bytes read as one.</summary>
    private static bool IsLogName(string name) =>
        LogExtensions.Any(extension => name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) || NumberedCopy().IsMatch(name);

    private static bool MaybeLog(string name) => MaybeExtensions.Any(extension => name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        && !name.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase)
        && !name.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase);

    /// <summary>A file whose first lines are entries with times: two or more lines in a format with timestamps.</summary>
    internal static bool LooksLikeLog(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[SniffBytes];
            int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            var lines = Encoding.UTF8.GetString(buffer, 0, read).ReplaceLineEndings("\n").Split('\n').Where(line => line.Length > 0).ToArray();
            if (lines.Length == 0) return false;
            var format = AppLogFormatDetector.Detect(lines);
            if (format == AppLogFormat.Plain) return false;
            if (!AppLogFormatDetector.IsJson(format)) return true;
            return lines.Count(line => AppLogJson.TryHead(format, Encoding.UTF8.GetBytes(line), out var head) && head.Time is not null) >= Math.Min(2, lines.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The walk, with its limits and what it found so far.</summary>
    private sealed class Search(CancellationToken cancellationToken)
    {
        private readonly HashSet<string> _seenFolders = new(StringComparer.OrdinalIgnoreCase), _seenFiles = new(StringComparer.OrdinalIgnoreCase);
        private int _files, _sniffs;
        public List<(AppLogFile File, string Origin)> Found { get; } = [];
        public List<string> Searched { get; } = [];
        public bool Truncated { get; private set; }

        /// <summary>Files a name marks as logs, and .txt or .json files whose first lines read as entries with times; <paramref name="depth"/> folders down.</summary>
        public void Folder(string folder, string origin, int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(folder)) return;
            if (_seenFolders.Count >= MaxFolders)
            {
                Truncated = true;
                return;
            }
            if (!_seenFolders.Add(Path.GetFullPath(folder))) return;
            Searched.Add(folder);
            string[] files, folders;
            try
            {
                files = Directory.GetFiles(folder);
                folders = depth > 0 ? Directory.GetDirectories(folder) : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }
            foreach (string file in files)
            {
                if (_files >= MaxFiles)
                {
                    Truncated = true;
                    return;
                }
                _files++;
                string name = Path.GetFileName(file);
                if (IsLogName(name) || MaybeLog(name) && Sniff(file)) Add(file, origin);
            }
            // A linked folder can lead anywhere on the machine, so the walk goes into real folders only.
            foreach (string child in folders) if (!IsLink(new DirectoryInfo(child))) Folder(child, origin, depth - 1);
        }

        /// <summary>The files a configured path names: the path itself, and the files of its rolling set beside it.</summary>
        public void Pattern(string path, string origin)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string directory = Path.GetDirectoryName(path) ?? "";
            string name = Path.GetFileName(path);
            // A wildcard in a folder (NLog's ${logger}/${shortdate}.log): search from the last folder without one.
            int wild = directory.IndexOf('*');
            if (wild >= 0)
            {
                string root = Path.GetDirectoryName(directory[..wild]) ?? directory[..wild];
                Folder(root, origin, MaxDepth);
                return;
            }
            if (!Directory.Exists(directory)) return;
            if (!_seenFolders.Contains(Path.GetFullPath(directory))) Searched.Add(directory);
            string extension = Path.GetExtension(name);
            string stem = Path.GetFileNameWithoutExtension(name).Replace("*", "", StringComparison.Ordinal);
            string[] files;
            try
            {
                files = Directory.GetFiles(directory, stem + "*" + extension + "*");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return;
            }
            foreach (string file in files.Take(MaxFiles))
            {
                if (_files >= MaxFiles)
                {
                    Truncated = true;
                    return;
                }
                _files++;
                string fileName = Path.GetFileName(file);
                // The settings name the file, but they are the project's text: what they name must still be a log, by its name or its first lines.
                bool named = fileName.Equals(name, StringComparison.OrdinalIgnoreCase) || SetKey(fileName) != fileName || IsLogName(fileName);
                if (named && (IsLogName(fileName) || MaybeLog(fileName) && Sniff(file))) Add(file, origin);
            }
        }

        private bool Sniff(string file)
        {
            if (_sniffs >= MaxSniffs)
            {
                Truncated = true;
                return false;
            }
            _sniffs++;
            return LooksLikeLog(file);
        }

        private void Add(string file, string origin)
        {
            string full = Path.GetFullPath(file);
            if (!_seenFiles.Add(full)) return;
            try
            {
                var info = new FileInfo(full);
                // A linked file stands for whatever it leads to, which need not be a log: it is left out, so its name can't open another file.
                if (IsLink(info)) return;
                Found.Add((new AppLogFile(full, info.Length, info.LastWriteTimeUtc), origin));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        /// <summary>A symbolic link or junction; one that can't be looked at counts as a link.</summary>
        private static bool IsLink(FileSystemInfo info)
        {
            try
            {
                return info.LinkTarget is not null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }
    }
}
