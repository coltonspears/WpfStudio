using System.IO;
using WpfStudio.Contracts;

namespace WpfStudio.PreviewHost;

/// <summary>The files a view names, such as a neighboring resource dictionary, a picture or a design data file, which can change while its own text does not.</summary>
internal static class PreviewSourceFiles
{
    private const string Component = ";component/";
    private const int MaximumFiles = 256;
    private const long MaximumDictionaryLength = 2_000_000;
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xaml", ".xml", ".json", ".txt", ".rtf",
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".tif", ".tiff", ".wdp", ".hdp",
        ".ttf", ".otf", ".ttc", ".cur", ".ani", ".wav", ".mp3", ".mp4", ".wmv"
    };

    /// <summary>
    /// Whether a file that the view names, or that a dictionary among them names in turn, was written or removed after <paramref name="timeUtc"/>.
    /// A file that is only read from the build counts as well: saying yes costs a render, and saying no wrongly shows an old view.
    /// </summary>
    public static bool AnyWrittenSince(DateTime timeUtc, PreviewRequest request, XamlContent content)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<(string? Folder, XamlContent Content)>();
        pending.Enqueue((Path.IsPathFullyQualified(request.Path) ? Path.GetDirectoryName(Path.GetFullPath(request.Path)) : null, content));
        while (pending.Count > 0)
        {
            var (folder, current) = pending.Dequeue();
            foreach (string name in current.Values.SelectMany(FileNames).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (string path in Candidates(name, folder, request.ProjectDirectory))
            {
                if (!visited.Add(path)) continue;
                var file = new FileInfo(path);
                if (!file.Exists)
                {
                    if (MayBeRemovedSince(timeUtc, file))
                    {
                        return true;
                    }

                    continue;
                }

                // A file copied over another keeps its old writing time, but its creation is new.
                if (visited.Count > MaximumFiles || file.LastWriteTimeUtc >= timeUtc || file.CreationTimeUtc >= timeUtc) return true;
                if (!file.Extension.Equals(".xaml", StringComparison.OrdinalIgnoreCase) || file.Length > MaximumDictionaryLength) continue;
                if (ReadDictionary(path) is { } dictionary) pending.Enqueue((file.DirectoryName, dictionary));
            }
        }
        return false;
    }

    /// <summary>
    /// Whether a file that is not there may have been until after <paramref name="timeUtc"/>. Removing or renaming something writes
    /// the folder it was in, which is the nearest one still there when folders went with it.
    /// </summary>
    private static bool MayBeRemovedSince(DateTime timeUtc, FileInfo missing)
    {
        var folder = missing.Directory;
        while (folder is not null && !folder.Exists)
        {
            folder = folder.Parent;
        }

        return folder is not null && folder.LastWriteTimeUtc >= timeUtc;
    }

    /// <summary>The file names in a value: the value itself, or an argument of a markup extension such as <c>{d:DesignData Source=Customers.xaml}</c>.</summary>
    private static IEnumerable<string> FileNames(string value)
    {
        if (value.Length > 4096 || value.IndexOf('.') < 0) yield break;
        string[] parts = value[0] == '{' ? value.Split('{', '}', ',', '=', '\'') : [value];
        foreach (string part in parts)
        {
            string name = part.Trim();
            if (HasKnownExtension(name))
            {
                yield return name;
            }

            // A font names its family after the file: Fonts/Brand.ttf#Brand.
            int fragment = name.IndexOf('#');
            if (fragment > 0 && HasKnownExtension(name[..fragment]))
            {
                yield return name[..fragment];
            }

            // An argument without a name stands behind that of its extension: {d:DesignData My Customers.xaml}.
            int space = name.IndexOf(' ');
            if (value[0] == '{' && space > 0 && HasKnownExtension(name[(space + 1)..]))
            {
                yield return name[(space + 1)..].TrimStart();
            }
        }
    }

    private static bool HasKnownExtension(string name)
    {
        int dot = name.LastIndexOf('.');
        return dot >= 0 && name.Length <= 1024 && Extensions.Contains(name[dot..]);
    }

    private static IEnumerable<string> Candidates(string name, string? folder, string? projectDirectory)
    {
        if (name.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            if (Uri.TryCreate(name, UriKind.Absolute, out var uri)) yield return uri.LocalPath;
            yield break;
        }
        int authority = name.IndexOf(":,,,", StringComparison.Ordinal);
        if (authority >= 0) name = name[(authority + 4)..];
        int component = name.IndexOf(Component, StringComparison.OrdinalIgnoreCase);
        bool isRooted = authority >= 0 || component >= 0 || name.StartsWith('/') && !name.StartsWith("//", StringComparison.Ordinal);
        if (component >= 0) name = name[(component + Component.Length)..];
        if (isRooted) name = name.TrimStart('/');
        else if (folder is not null && Combine(folder, name) is { } beside) yield return beside;
        if (!string.IsNullOrWhiteSpace(projectDirectory) && Combine(projectDirectory!, name) is { } inProject) yield return inProject;
    }

    private static string? Combine(string folder, string name)
    {
        try
        {
            return Path.GetFullPath(Path.Combine(folder, Uri.UnescapeDataString(name)));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static XamlContent? ReadDictionary(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return XamlContent.Read(reader.ReadToEnd());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
