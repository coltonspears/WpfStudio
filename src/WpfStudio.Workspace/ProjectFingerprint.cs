using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.Core.IO;

namespace WpfStudio.Workspace;

/// <summary>
/// Tells whether MSBuild would still read the same projects: which files the project folders hold, and the state of the files the
/// projects import. A saved model whose fingerprint is unchanged needs no refresh, which spares a start the design-time build of every
/// project. What cannot be told from the files alone, such as an import whose path MSBuild has to work out, gives no fingerprint, and
/// the model is refreshed as before.
/// </summary>
/// <remarks>What files contain matters only for the ones MSBuild reads. The text of a source file is read afresh by every start.</remarks>
internal static class ProjectFingerprint
{
    /// <summary>Above this many files, looking at them takes about as long as it saves.</summary>
    private const int MaximumFiles = 60_000;

    /// <summary>Files MSBuild finds by name in the folders above a project. <see cref="SolutionCache"/> compares them one by one.</summary>
    private static readonly string[] FoundByName = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"];

    /// <summary>Configuration for analyzers that applies to every folder below it.</summary>
    private static readonly string[] AnalyzerConfigurations = [".editorconfig", ".globalconfig"];

    /// <summary>Properties that lead into the SDK or Visual Studio, whose version is compared on its own.</summary>
    private static readonly string[] ToolsetProperties =
    [
        "$(MSBuildExtensionsPath", "$(MSBuildToolsPath", "$(MSBuildBinPath)", "$(MSBuildToolsRoot)", "$(MSBuildSDKsPath)", "$(MSBuildUserExtensionsPath)",
        "$(VSToolsPath)", "$(MSBuildFrameworkToolsPath)", "$(NETCoreSdkDirectory)", "$(NetCoreTargetingPackRoot)", "$(CustomBeforeMicrosoft", "$(CustomAfterMicrosoft"
    ];

    /// <summary>
    /// The fingerprint of <paramref name="projects"/>, or null when there is none to be had.
    /// </summary>
    /// <param name="documents">Every file the model compiles or reads. Those outside the project folders have the folder they are in looked at too.</param>
    /// <param name="solutionDirectory">What <c>$(SolutionDir)</c> stands for, or null when the projects were opened without a solution.</param>
    /// <param name="unchangedSince">When the model started loading, if it is being saved now: a change seen since then may have come too late for it, so it gets no fingerprint.</param>
    public static string? Compute(IReadOnlyCollection<string> projects, IEnumerable<string> documents, string? solutionDirectory, DateTime? unchangedSince, CancellationToken cancellationToken = default)
    {
        try
        {
            return new Reader(solutionDirectory, unchangedSince, cancellationToken).Read(projects, documents);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private sealed class Reader(string? solutionDirectory, DateTime? unchangedSince, CancellationToken cancellationToken)
    {
        private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _lines = [];
        // The folders whose files are in, and those of them whose subfolders are too.
        private readonly HashSet<string> _folders = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _trees = new(StringComparer.OrdinalIgnoreCase);
        // Which files were followed for which project directory: $(MSBuildProjectDirectory) leads each project somewhere else.
        private readonly HashSet<string> _imports = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, XDocument> _documents = new(StringComparer.OrdinalIgnoreCase);

        public string? Read(IReadOnlyCollection<string> projects, IEnumerable<string> documents)
        {
            var directories = projects.Select(project => Path.GetDirectoryName(Path.GetFullPath(project))!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var roots = Topmost(directories);
            foreach (var root in roots)
                if (!AddFolder(root, recursive: true)) return null;
            // A shared file is compiled from outside; one added beside it is likely to be wanted too, as by a wildcard.
            foreach (var folder in documents.Where(path => !IsBelow(path, roots)).Select(path => Path.GetDirectoryName(Path.GetFullPath(path))!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray())
                if (!AddFolder(folder, recursive: false)) return null;
            foreach (var project in projects)
            {
                if (!AddState(project + ".user")) return null;
                if (!AddImports(Path.GetFullPath(project), Path.GetDirectoryName(Path.GetFullPath(project))!, roots)) return null;
            }
            // From every project up, not only from the topmost ones: a project inside another's folder can have files of its own on the way.
            var above = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var start in directories)
                for (var directory = start; directory is not null && above.Add(directory); directory = Path.GetDirectoryName(directory))
                {
                    foreach (var name in AnalyzerConfigurations) AddPresence(Path.Combine(directory, name));
                    if (!AddState(Path.Combine(directory, "Directory.Build.rsp"))) return null;
                    foreach (var name in FoundByName)
                        if (Path.Combine(directory, name) is var file && File.Exists(file) && !AddImports(file, projectDirectory: null, roots)) return null;
                }
            _lines.Sort(StringComparer.Ordinal);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', _lines))));
        }

        /// <summary>The folders that are not below another one of them.</summary>
        private static string[] Topmost(IEnumerable<string> folders)
        {
            var kept = new List<string>();
            foreach (var folder in folders.OrderBy(folder => folder.Length))
                if (!IsBelow(folder, kept)) kept.Add(folder);
            return [.. kept];
        }

        private static bool IsBelow(string path, IEnumerable<string> folders) =>
            folders.Any(folder => path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

        /// <summary>Adds the names of a folder's files. False when there are too many to look at, or the folder changed while the model was loading.</summary>
        private bool AddFolder(string folder, bool recursive)
        {
            var pending = new Stack<DirectoryInfo>();
            pending.Push(new(folder));
            while (pending.TryPop(out var directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var filesAreIn = !_folders.Add(directory.FullName);
                if (recursive ? !_trees.Add(directory.FullName) : filesAreIn) continue;
                if (!directory.Exists) return false;
                var entries = directory.GetFileSystemInfos();
                if (unchangedSince is { } since && directory.LastWriteTimeUtc >= since && !OnlyOutputWasAdded(directory, entries, since)) return false;
                foreach (var entry in entries)
                {
                    if (entry is DirectoryInfo child)
                    {
                        // The same folders the .NET SDK leaves out: build output, and names with a leading dot.
                        if (recursive && !IsOutput(child) && child.Name != "node_modules" && !child.Name.StartsWith('.') && !child.Attributes.HasFlag(FileAttributes.ReparsePoint))
                            pending.Push(child);
                    }
                    else if (!filesAreIn && !entry.Name.EndsWith(".user", StringComparison.OrdinalIgnoreCase))
                    {
                        _lines.Add("file|" + entry.FullName.ToUpperInvariant());
                        if (_lines.Count > MaximumFiles) return false;
                    }
                }
            }
            return true;
        }

        private static bool IsOutput(FileSystemInfo entry) => entry is DirectoryInfo { Name: "bin" or "obj" };

        /// <summary>
        /// Whether the last thing that happened in a folder is that it got its bin or obj folder, which the first load of a project
        /// that was never built creates.
        /// </summary>
        private static bool OnlyOutputWasAdded(DirectoryInfo directory, FileSystemInfo[] entries, DateTime since)
        {
            var added = entries.Where(entry => entry.CreationTimeUtc >= since).ToArray();
            return added.Length > 0 && added.All(IsOutput) && directory.LastWriteTimeUtc - added.Max(entry => entry.CreationTimeUtc) < TimeSpan.FromMilliseconds(50);
        }

        private void AddPresence(string path)
        {
            if (_seen.Add("?" + path)) _lines.Add($"config|{path.ToUpperInvariant()}|{File.Exists(path)}");
        }

        /// <summary>Adds the time and size of a file. False when it was written while the model was loading.</summary>
        private bool AddState(string path)
        {
            if (!_seen.Add(path)) return true;
            var file = new FileInfo(path);
            _lines.Add(file.Exists ? $"state|{path.ToUpperInvariant()}|{file.LastWriteTimeUtc.Ticks}|{file.Length}" : $"state|{path.ToUpperInvariant()}|none");
            return unchangedSince is not { } since || !file.Exists || file.LastWriteTimeUtc < since;
        }

        /// <summary>
        /// Adds a file MSBuild reads, and those it imports. False when what it brings in cannot be told without evaluating it.
        /// </summary>
        /// <param name="projectDirectory">What <c>$(MSBuildProjectDirectory)</c> stands for, or null in a file several projects import.</param>
        private bool AddImports(string file, string? projectDirectory, IReadOnlyList<string> roots)
        {
            if (!_imports.Add(projectDirectory + "|" + file)) return true;
            if (!AddState(file)) return false;
            if (!File.Exists(file)) return true;
            var directory = Path.GetDirectoryName(file)!;
            if (!_documents.TryGetValue(file, out var document))
            {
                using var stream = SharedFile.OpenRead(file);
                _documents.Add(file, document = XDocument.Load(stream));
            }
            foreach (var element in document.Descendants())
            {
                if (element.Name.LocalName is "Import" && element.Attribute("Sdk") is null)
                {
                    if ((string?)element.Attribute("Project") is not { Length: > 0 } import || IsToolset(import) || IsFoundByName(import)) continue;
                    if (Expand(import, directory, projectDirectory) is not { } path || path.Contains('*')) return false;
                    if (!AddImports(Path.GetFullPath(path, directory), projectDirectory, roots)) return false;
                }
                // Items in a target are made while building, not while the project is read.
                else if ((string?)element.Attribute("Include") is { } include && include.Contains('*') && !element.Ancestors().Any(ancestor => ancestor.Name.LocalName == "Target"))
                {
                    foreach (var pattern in include.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(pattern => pattern.Contains('*')))
                    {
                        // Relative to the project, whose folder is looked at already.
                        if (!pattern.Contains("..", StringComparison.Ordinal) && !pattern.Contains("$(", StringComparison.Ordinal) && !Path.IsPathRooted(pattern)) continue;
                        if (Expand(pattern, directory, projectDirectory) is not { } path) return false;
                        if (projectDirectory is null && !Path.IsPathRooted(path)) return false;
                        var full = Path.GetFullPath(path[..path.IndexOf('*')] + "x", projectDirectory ?? directory);
                        if (Path.GetDirectoryName(full) is not { } folder || !Directory.Exists(folder)) continue;
                        if (!roots.Contains(folder, StringComparer.OrdinalIgnoreCase) && !IsBelow(folder, roots) && !AddFolder(folder, recursive: true)) return false;
                    }
                }
            }
            return true;
        }

        private static bool IsToolset(string import) => ToolsetProperties.Any(property => import.StartsWith(property, StringComparison.OrdinalIgnoreCase));

        /// <summary>An import of the next Directory.Build file up, as nested ones write it. All of those are read anyway.</summary>
        private static bool IsFoundByName(string import) => import.Contains("FileAbove", StringComparison.OrdinalIgnoreCase) && FoundByName.Any(name => import.Contains(name, StringComparison.OrdinalIgnoreCase));

        /// <summary>The path with the properties whose value is certain put in; null when another one is left.</summary>
        private string? Expand(string path, string directory, string? projectDirectory)
        {
            path = Replace(path, "$(MSBuildThisFileDirectory)", directory + Path.DirectorySeparatorChar);
            if (projectDirectory is not null)
            {
                path = Replace(path, "$(MSBuildProjectDirectory)", projectDirectory);
                path = Replace(path, "$(ProjectDir)", projectDirectory + Path.DirectorySeparatorChar);
            }
            if (solutionDirectory is not null) path = Replace(path, "$(SolutionDir)", solutionDirectory + Path.DirectorySeparatorChar);
            return path.Contains("$(", StringComparison.Ordinal) || path.Contains("@(", StringComparison.Ordinal) ? null : Uri.UnescapeDataString(path);
        }

        private static string Replace(string text, string property, string value) => text.Replace(property, value, StringComparison.OrdinalIgnoreCase);
    }
}
