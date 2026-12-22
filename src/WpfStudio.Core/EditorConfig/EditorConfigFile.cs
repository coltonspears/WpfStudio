namespace WpfStudio.Core.EditorConfig;

/// <summary>One <c>[glob]</c> section of an <c>.editorconfig</c> file and its properties, in file order.</summary>
public sealed record EditorConfigSection(EditorConfigGlob Glob, IReadOnlyList<KeyValuePair<string, string>> Properties);

/// <summary>
/// A parsed <c>.editorconfig</c> file. Keys are lower case; values keep their text and are compared without regard to
/// case by the readers that need them. Lines that start with <c>#</c> or <c>;</c> are comments: the specification has no
/// comments at the end of a line, so <c>indent_size = 4 # four</c> has the value <c>4 # four</c>.
/// </summary>
public sealed class EditorConfigFile
{
    private EditorConfigFile(string path, bool isRoot, IReadOnlyList<EditorConfigSection> sections)
    {
        Path = path;
        IsRoot = isRoot;
        Sections = sections;
    }

    public string Path { get; }
    /// <summary><c>root = true</c> in the preamble: files in folders above are not read.</summary>
    public bool IsRoot { get; }
    public IReadOnlyList<EditorConfigSection> Sections { get; }

    public static EditorConfigFile Parse(string path, string text, bool ignoreCase)
    {
        var sections = new List<EditorConfigSection>();
        bool isRoot = false, inSection = false;
        EditorConfigGlob? glob = null;
        List<KeyValuePair<string, string>>? properties = null;
        void Close()
        {
            if (glob is not null) sections.Add(new(glob, properties!));
        }
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';') continue;
            if (line[0] == '[')
            {
                // The section name runs to the last closing bracket, so a name may itself hold brackets: [[ab]].cs].
                var end = line.LastIndexOf(']');
                if (end <= 1) continue;
                Close();
                inSection = true;
                var name = line[1..end];
                if (name.Length > 4096)
                {
                    glob = null;
                    properties = null;
                    continue;
                }
                glob = EditorConfigGlob.Parse(name, ignoreCase);
                properties = [];
                continue;
            }
            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0) continue;
            var key = line[..equals].Trim().ToLowerInvariant();
            var value = line[(equals + 1)..].Trim();
            if (key.Length is 0 or > 1024 || value.Length > 4096) continue;
            if (!inSection)
            {
                // Only root means something before the first section.
                if (key == "root") isRoot = value.Equals("true", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            properties?.Add(new(key, value));
        }
        Close();
        return new(path, isRoot, sections);
    }
}
