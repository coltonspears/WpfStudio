using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Core.Packages;

/// <summary>A nuget.config and its text.</summary>
public sealed record PackageFeedConfigFile(string Path, string Text);

/// <summary>
/// What the nuget.config chain says about sources: which file defines each source (by name), and the package source mapping. Read only:
/// nothing here writes a config file.
/// </summary>
/// <param name="Unreadable">Config files that are not valid XML; NuGet itself fails on them, so they are named rather than skipped silently.</param>
public sealed record PackageFeedConfigChain(IReadOnlyDictionary<string, string> SourceFiles, PackageFeedMapping Mapping, IReadOnlyList<string> Unreadable)
{
    public static PackageFeedConfigChain Empty { get; } = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), PackageFeedMapping.None, []);
}

/// <summary>Finds and reads the nuget.config files that apply to a folder, the way NuGet layers them.</summary>
public static class PackageFeedConfig
{
    /// <summary>The user's own config: %AppData%\NuGet\NuGet.Config on Windows, ~/.nuget/NuGet/NuGet.Config elsewhere.</summary>
    public static string UserConfigPath() => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NuGet", "NuGet.Config")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "NuGet", "NuGet.Config");

    /// <summary>
    /// The config files that apply to <paramref name="directory"/>, closest first: a nuget.config (in any letter case) in the folder and in
    /// each folder above it, then the user's config when it exists. Machine-wide configs are not read.
    /// </summary>
    public static IReadOnlyList<string> Discover(string directory, string? userConfig)
    {
        var files = new List<string>();
        for (var current = new DirectoryInfo(Path.GetFullPath(directory)); current is not null; current = current.Parent)
        {
            try
            {
                if (!current.Exists) continue;
                files.AddRange(current.EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive, RecurseSubdirectories = false })
                    .Where(file => file.Name.Equals("nuget.config", StringComparison.OrdinalIgnoreCase)).Select(file => file.FullName).Order(StringComparer.Ordinal));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        if (userConfig is not null && File.Exists(userConfig) && !files.Contains(userConfig, StringComparer.OrdinalIgnoreCase)) files.Add(userConfig);
        return files;
    }

    /// <summary>The nearest nuget.config at or above <paramref name="directory"/>, which a new source is saved to by default; null when there is none.</summary>
    public static string? Nearest(string directory, string? userConfig) =>
        Discover(directory, null).FirstOrDefault(path => userConfig is null || !path.Equals(userConfig, StringComparison.OrdinalIgnoreCase));

    /// <summary>The minimal nuget.config written before the first source is saved to a new file; it holds no source and no credential.</summary>
    public const string NewFileText = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<configuration>\n  <packageSources />\n</configuration>\n";

    /// <summary>Reads the chain, given closest first. NuGet applies the farthest file first and lets each closer one add, remove or clear.</summary>
    public static PackageFeedConfigChain Read(IReadOnlyList<PackageFeedConfigFile> closestFirst)
    {
        var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var mapping = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var unreadable = new List<string>();
        foreach (var file in closestFirst.Reverse())
        {
            XElement root;
            try
            {
                root = XDocument.Parse(file.Text).Root ?? throw new XmlException("No root element.");
            }
            catch (XmlException)
            {
                unreadable.Add(file.Path);
                continue;
            }
            foreach (var section in Children(root, "packageSources"))
                foreach (var entry in section.Elements())
                {
                    var key = (string?)entry.Attribute("key");
                    if (Is(entry, "clear")) sources.Clear();
                    else if (key is null) continue;
                    else if (Is(entry, "add")) sources[key] = file.Path;
                    else if (Is(entry, "remove")) sources.Remove(key);
                }
            foreach (var section in Children(root, "packageSourceMapping"))
                foreach (var entry in section.Elements())
                {
                    if (Is(entry, "clear"))
                    {
                        mapping.Clear();
                        continue;
                    }
                    if (!Is(entry, "packageSource") || (string?)entry.Attribute("key") is not { Length: > 0 } key) continue;
                    if (!mapping.TryGetValue(key, out var patterns)) mapping[key] = patterns = [];
                    foreach (var package in entry.Elements().Where(element => Is(element, "package")))
                        if ((string?)package.Attribute("pattern") is { Length: > 0 } pattern && !patterns.Contains(pattern.Trim(), StringComparer.OrdinalIgnoreCase)) patterns.Add(pattern.Trim());
                }
        }
        return new(sources, new(mapping.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)pair.Value, StringComparer.OrdinalIgnoreCase)), unreadable);
    }

    /// <summary>Discovers and reads the chain for a folder. Does file I/O: call it off the UI thread.</summary>
    public static PackageFeedConfigChain Load(string directory, string? userConfig)
    {
        var files = new List<PackageFeedConfigFile>();
        foreach (var path in Discover(directory, userConfig))
        {
            try
            {
                files.Add(new(path, File.ReadAllText(path)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return Read(files);
    }

    private static IEnumerable<XElement> Children(XElement root, string name) => root.Elements().Where(element => Is(element, name));
    private static bool Is(XElement element, string name) => element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// packageSourceMapping: which sources a package ID may be restored from. NuGet picks the most specific pattern that matches the ID (an
/// exact ID before any prefix, then the longest prefix ending in *), and every source that lists that pattern is allowed.
/// </summary>
public sealed record PackageFeedMapping(IReadOnlyDictionary<string, IReadOnlyList<string>> PatternsBySource)
{
    public static PackageFeedMapping None { get; } = new(new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));

    public bool IsEmpty => PatternsBySource.All(pair => pair.Value.Count == 0);

    /// <summary>The winning pattern and its sources for an ID; null when there is no mapping, or no pattern matches (then no source may restore it).</summary>
    public PackageFeedMappingMatch? Find(string packageId)
    {
        var id = packageId.Trim();
        if (IsEmpty || id.Length == 0) return null;
        var best = -1;
        string? pattern = null;
        var sources = new List<string>();
        foreach (var (source, patterns) in PatternsBySource)
            foreach (var candidate in patterns)
            {
                var score = Score(candidate, id);
                if (score < 0 || score < best) continue;
                if (score > best)
                {
                    best = score;
                    pattern = candidate;
                    sources.Clear();
                }
                if (!sources.Contains(source, StringComparer.OrdinalIgnoreCase)) sources.Add(source);
            }
        return pattern is null ? null : new(pattern, sources);
    }

    /// <summary>A sentence for the package details; null when the solution has no source mapping.</summary>
    public string? Describe(string packageId)
    {
        if (IsEmpty || string.IsNullOrWhiteSpace(packageId)) return null;
        return Find(packageId) is { } match
            ? $"Source mapping: {packageId.Trim()} is restored only from {string.Join(", ", match.Sources)} (pattern {match.Pattern})."
            : $"Source mapping: no pattern matches {packageId.Trim()}, so restore will not find it on any source until one is mapped.";
    }

    /// <summary>True when the mapping is in force and does not let <paramref name="source"/> provide the ID.</summary>
    public bool Excludes(string packageId, string source) =>
        !IsEmpty && !(Find(packageId)?.Sources.Contains(source, StringComparer.OrdinalIgnoreCase) ?? false);

    /// <summary>An exact ID scores above every prefix; a prefix scores its length; no match is -1.</summary>
    private static int Score(string pattern, string id)
    {
        if (pattern.EndsWith('*'))
        {
            var prefix = pattern[..^1];
            return id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? prefix.Length : -1;
        }
        return pattern.Equals(id, StringComparison.OrdinalIgnoreCase) ? int.MaxValue : -1;
    }
}

public sealed record PackageFeedMappingMatch(string Pattern, IReadOnlyList<string> Sources);
