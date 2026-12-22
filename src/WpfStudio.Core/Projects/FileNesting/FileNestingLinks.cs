using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Core.Projects.FileNesting;

/// <summary>
/// The <c>DependentUpon</c> links a project file declares, such as <c>Resources.Designer.cs</c> under
/// <c>Resources.resx</c>, grouped by folder for <see cref="FileNestingRules.Plan"/>. <c>DependentUpon</c> names a file
/// beside the item; a link to a file in another folder, or one written with wildcards or properties that only MSBuild
/// can expand, is left out.
/// </summary>
public sealed class FileNestingLinks
{
    /// <summary>Larger than any hand-written project file; such a file is not read for links.</summary>
    private const long LargestProjectFile = 4_000_000;
    private readonly Dictionary<string, Dictionary<string, string>> _byFolder;
    private FileNestingLinks(Dictionary<string, Dictionary<string, string>> byFolder) => _byFolder = byFolder;

    public static FileNestingLinks None { get; } = new(new(StringComparer.OrdinalIgnoreCase));

    /// <summary>How many links the project declares within a folder.</summary>
    public int Count => _byFolder.Values.Sum(links => links.Count);

    /// <summary>Each linked file's name in <paramref name="folder"/> and the name it depends upon; null when the folder has none.</summary>
    public IReadOnlyDictionary<string, string>? InFolder(string folder) =>
        _byFolder.TryGetValue(Path.TrimEndingDirectorySeparator(folder), out var links) ? links : null;

    /// <summary>
    /// The links of the project file on disk; none when it cannot be read or is no XML. The file is parsed again only
    /// when its time or size changed, since Solution Explorer asks on every rebuild and every change of its filter.
    /// </summary>
    public static FileNestingLinks Read(string projectPath)
    {
        try
        {
            var file = new FileInfo(projectPath);
            if (!file.Exists || file.Length > LargestProjectFile) return None;
            var stamp = (file.LastWriteTimeUtc, file.Length);
            lock (Cache)
                if (Cache.TryGetValue(file.FullName, out var known) && known.Stamp == stamp) return known.Links;
            var links = Parse(projectPath, File.ReadAllText(projectPath));
            lock (Cache)
            {
                if (Cache.Count >= CachedProjects) Cache.Clear();
                Cache[file.FullName] = (stamp, links);
            }
            return links;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return None;
        }
    }

    private const int CachedProjects = 256;
    private static readonly Dictionary<string, ((DateTime, long) Stamp, FileNestingLinks Links)> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The links in <paramref name="projectText"/>, the text of the project file at <paramref name="projectPath"/>.</summary>
    public static FileNestingLinks Parse(string projectPath, string projectText)
    {
        if (!projectText.Contains("DependentUpon", StringComparison.OrdinalIgnoreCase)) return None;
        XDocument document;
        try
        {
            document = XDocument.Parse(projectText);
        }
        catch (XmlException)
        {
            return None;
        }
        var projectDirectory = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var byFolder = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in document.Descendants().Where(element => element.Parent?.Name.LocalName == "ItemGroup"))
        {
            var dependentUpon = (item.Elements().FirstOrDefault(element => element.Name.LocalName == "DependentUpon")?.Value ?? item.Attribute("DependentUpon")?.Value)?.Trim();
            if (string.IsNullOrEmpty(dependentUpon) || IsPattern(dependentUpon)) continue;
            var include = item.Attribute("Include")?.Value ?? item.Attribute("Update")?.Value;
            if (include is null) continue;
            foreach (var part in include.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (IsPattern(part) || Resolve(part, projectDirectory) is not { } child || Resolve(dependentUpon, Path.GetDirectoryName(child)!) is not { } parent) continue;
                var folder = Path.GetDirectoryName(child)!;
                if (!folder.Equals(Path.GetDirectoryName(parent), StringComparison.OrdinalIgnoreCase)) continue;
                if (!byFolder.TryGetValue(folder, out var links)) byFolder[folder] = links = new(StringComparer.OrdinalIgnoreCase);
                links[Path.GetFileName(child)] = Path.GetFileName(parent);
            }
        }
        return byFolder.Count == 0 ? None : new(byFolder);
    }

    /// <summary>A wildcard, property, item or metadata reference: something only MSBuild can turn into paths.</summary>
    private static bool IsPattern(string value) => value.IndexOfAny(['*', '?']) >= 0 || value.Contains("$(", StringComparison.Ordinal) || value.Contains("@(", StringComparison.Ordinal) || value.Contains("%(", StringComparison.Ordinal);

    /// <summary>The full path a literal names from <paramref name="directory"/>; project files write backslashes, which mean the same on every system.</summary>
    private static string? Resolve(string value, string directory)
    {
        try
        {
            return Path.GetFullPath(value.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar), directory);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}
