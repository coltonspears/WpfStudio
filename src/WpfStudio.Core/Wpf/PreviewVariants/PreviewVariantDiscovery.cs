using System.Text.RegularExpressions;
using System.Xml;
using WpfStudio.Core.Resx;

namespace WpfStudio.Core.Wpf.PreviewVariants;

/// <summary>The cultures and themes found for one view's project.</summary>
public sealed record PreviewVariantScan(IReadOnlyList<PreviewVariantCulture> Cultures, IReadOnlyList<PreviewVariantTheme> Themes);

/// <summary>
/// Finds what a project's variants can be: the cultures it has resources for, from its <c>*.&lt;culture&gt;.resx</c> files
/// and the satellite folders of its build output, and the resource dictionaries that look like themes. One walk of the
/// project folder, bounded, when the variants window opens; never at startup.
/// </summary>
public static partial class PreviewVariantDiscovery
{
    /// <summary>Offered whatever the project has: plain, long words, right to left, and wide characters.</summary>
    public static IReadOnlyList<string> AlwaysOffered { get; } = ["en-US", "de-DE", "ar-SA", "ja-JP"];

    /// <summary>Folders a walk never enters: build output, tools' state and packages.</summary>
    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "node_modules", "packages", "TestResults" };
    private const int MaximumFiles = 20_000;
    private const int MaximumThemes = 40;
    private const int MaximumThemeBytes = 2_000_000;

    /// <summary>
    /// Walks <paramref name="projectDirectory"/> for .resx and theme files and lists the culture folders of
    /// <paramref name="outputDirectory"/>. <paramref name="openTexts"/> holds the editors' text by full path, which is read
    /// instead of the file for a dictionary that is open.
    /// </summary>
    public static PreviewVariantScan Scan(string projectDirectory, string? outputDirectory, IReadOnlyDictionary<string, string>? openTexts = null, CancellationToken token = default)
    {
        var resx = new List<string>();
        var themes = new List<PreviewVariantTheme>();
        if (Directory.Exists(projectDirectory))
        {
            string root = Path.GetFullPath(projectDirectory);
            int files = 0;
            var folders = new Stack<string>([root]);
            while (folders.Count > 0 && files < MaximumFiles)
            {
                token.ThrowIfCancellationRequested();
                string folder = folders.Pop();
                IEnumerable<string> entries;
                try
                {
                    entries = Directory.EnumerateFileSystemEntries(folder).ToArray();
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
                foreach (string entry in entries)
                {
                    FileAttributes attributes;
                    try
                    {
                        attributes = File.GetAttributes(entry);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        continue;
                    }
                    string name = Path.GetFileName(entry);
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        // Links can loop; hidden folders (.git, .vs) and build output hold nothing a project authors.
                        if ((attributes & FileAttributes.ReparsePoint) == 0 && !name.StartsWith('.') && !SkippedFolders.Contains(name)) folders.Push(entry);
                        continue;
                    }
                    if (++files > MaximumFiles) break;
                    if (name.EndsWith(".resx", StringComparison.OrdinalIgnoreCase)) resx.Add(entry);
                    else if (name.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) && themes.Count < MaximumThemes)
                    {
                        string relative = Path.GetRelativePath(root, entry).Replace('\\', '/');
                        if (LooksLikeTheme(relative) && ReadText(entry, openTexts) is { } text && IsResourceDictionary(text)) themes.Add(new(entry, relative));
                    }
                }
            }
        }
        IReadOnlyList<string> satellites = outputDirectory is null ? [] : SatelliteCultures(outputDirectory);
        return new(Cultures(resx, satellites), themes);
    }

    /// <summary>The cultures the project has resources for: the culture of each <c>Name.&lt;culture&gt;.resx</c>, and each satellite folder's.</summary>
    public static IReadOnlyList<PreviewVariantCulture> Cultures(IEnumerable<string> resxPaths, IEnumerable<string> satelliteCultures)
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in resxPaths)
            if (ResxFamily.Split(path).Culture is { Length: > 0 } culture) names.Add(culture);
        foreach (string culture in satelliteCultures)
            if (PreviewVariantCatalog.IsCultureName(culture)) names.Add(ResxCultures.Normalize(culture));
        return [.. names.Select(name => new PreviewVariantCulture(name, FromProject: true))];
    }

    /// <summary>The folders beside a build's assembly that hold satellite assemblies (<c>de/App.resources.dll</c>), by culture name.</summary>
    public static IReadOnlyList<string> SatelliteCultures(string outputDirectory)
    {
        if (!Directory.Exists(outputDirectory)) return [];
        var cultures = new List<string>();
        try
        {
            foreach (string folder in Directory.EnumerateDirectories(outputDirectory))
            {
                string name = Path.GetFileName(folder);
                if (PreviewVariantCatalog.IsCultureName(name) && Directory.EnumerateFiles(folder, "*.resources.dll").Any()) cultures.Add(name);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        return cultures;
    }

    /// <summary>
    /// Whether a XAML file's path says it is a theme: it is under a <c>Themes</c> folder, or its name has the word Light, Dark,
    /// Theme or HighContrast in it (<c>DarkTheme.xaml</c>, <c>Colors.Light.xaml</c>, but not <c>Highlight.xaml</c>).
    /// </summary>
    public static bool LooksLikeTheme(string relativePath)
    {
        var parts = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        if (parts[..^1].Any(folder => folder.Equals("Themes", StringComparison.OrdinalIgnoreCase) || folder.Equals("Theme", StringComparison.OrdinalIgnoreCase))) return true;
        string stem = Path.GetFileNameWithoutExtension(parts[^1]);
        if (stem.Replace("-", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).Replace(".", "", StringComparison.Ordinal)
            .Contains("HighContrast", StringComparison.OrdinalIgnoreCase)) return true;
        return Words().Matches(stem).Any(word => word.Value.ToUpperInvariant() is "LIGHT" or "DARK" or "THEME" or "THEMES");
    }

    /// <summary>Whether the text's root element is a WPF ResourceDictionary. Reads no further than that element.</summary>
    public static bool IsResourceDictionary(string text)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true });
            return reader.MoveToContent() == XmlNodeType.Element && reader.LocalName == "ResourceDictionary"
                && reader.NamespaceURI == "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static string? ReadText(string path, IReadOnlyDictionary<string, string>? openTexts)
    {
        if (openTexts is not null && openTexts.TryGetValue(Path.GetFullPath(path), out string? open)) return open;
        try
        {
            return new FileInfo(path).Length > MaximumThemeBytes ? null : File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The words of a file name: runs of capitals, a capital and its lower-case letters, or lower-case letters and digits.</summary>
    [GeneratedRegex("[A-Z]+(?![a-z])|[A-Z][a-z0-9]*|[a-z0-9]+")]
    private static partial Regex Words();
}
