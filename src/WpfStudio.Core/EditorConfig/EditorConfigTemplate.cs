using System.Text;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.EditorConfig;

/// <summary>How a group of files is laid out, by majority: null where the files do not say (no indented lines, no line breaks).</summary>
public sealed record DetectedLayout(int Files, bool? UseSpaces, int? IndentSize, string? LineEnding, bool? FinalNewline);

/// <summary>
/// Writes a first <c>.editorconfig</c> for a solution: what the editor settings say, corrected by what the existing files
/// already do, so adopting it does not reformat the code base. Each kind of file (C#, XAML, project and XML files, JSON)
/// gets its own section when its files are indented differently from the rest.
/// </summary>
public static class EditorConfigTemplate
{
    private const int MaximumFiles = 600, MaximumFileLength = 256 * 1024;
    private static readonly string[] SkippedFolders = ["bin", "obj", ".git", ".vs", ".idea", "node_modules", "packages", "TestResults", "artifacts"];

    /// <summary>The groups a template has a section for, with the extensions of each.</summary>
    public static IReadOnlyList<(string Glob, string[] Extensions)> Groups { get; } =
    [
        ("*.cs", [".cs"]),
        ("*.xaml", [".xaml"]),
        ("*.{csproj,props,targets,xml,config,resx,manifest,nuspec}", [".csproj", ".props", ".targets", ".xml", ".config", ".resx", ".manifest", ".nuspec"]),
        ("*.json", [".json"]),
    ];

    /// <summary>Up to a few hundred source files under <paramref name="root"/>, without build output and tool folders.</summary>
    public static IReadOnlyList<(string Path, string Text)> Sample(string root, CancellationToken token = default)
    {
        var extensions = Groups.SelectMany(group => group.Extensions).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = new List<(string, string)>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0 && found.Count < MaximumFiles)
        {
            token.ThrowIfCancellationRequested();
            var directory = pending.Pop();
            try
            {
                foreach (var child in Directory.EnumerateDirectories(directory))
                    if (!SkippedFolders.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase)) pending.Push(child);
                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    if (found.Count >= MaximumFiles) break;
                    if (!extensions.Contains(Path.GetExtension(file))) continue;
                    var info = new FileInfo(file);
                    if (info.Length is 0 or > MaximumFileLength) continue;
                    found.Add((file, File.ReadAllText(file)));
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
        return found;
    }

    /// <summary>The layout most of <paramref name="files"/> use.</summary>
    public static DetectedLayout Detect(IEnumerable<string> files)
    {
        int count = 0, spaces = 0, tabs = 0, finalYes = 0, finalNo = 0;
        var sizes = new Dictionary<int, int>();
        var endings = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var text in files)
        {
            count++;
            var (fileSpaces, fileTabs, size) = Indentation(text);
            if (fileSpaces > fileTabs) spaces++; else if (fileTabs > fileSpaces) tabs++;
            if (size is { } s && fileSpaces > fileTabs) sizes[s] = sizes.GetValueOrDefault(s) + 1;
            if (SaveWhitespace.DominantLineEnding(text) is { } ending)
            {
                endings[ending] = endings.GetValueOrDefault(ending) + 1;
                if (text.EndsWith('\n') || text.EndsWith('\r')) finalYes++; else finalNo++;
            }
        }
        bool? useSpaces = spaces == 0 && tabs == 0 ? null : spaces >= tabs;
        int? indentSize = sizes.Count == 0 ? null : sizes.OrderByDescending(pair => pair.Value).ThenByDescending(pair => pair.Key).First().Key;
        string? lineEnding = endings.Count == 0 ? null : endings.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal).First().Key;
        bool? finalNewline = finalYes + finalNo == 0 ? null : finalYes >= finalNo;
        return new(count, useSpaces, indentSize, lineEnding, finalNewline);
    }

    // Lines indented with spaces and with tabs, and the step between nesting levels most of the space-indented lines show.
    private static (int Spaces, int Tabs, int? Size) Indentation(string text)
    {
        int spaces = 0, tabs = 0, previous = 0;
        var steps = new Dictionary<int, int>();
        foreach (var line in TextDiff.SplitLines(text))
        {
            if (line.Length == 0 || line.Trim().Length == 0) continue;
            if (line[0] == '\t')
            {
                tabs++;
                previous = 0;
                continue;
            }
            var width = 0;
            while (width < line.Length && line[width] == ' ') width++;
            // A line continuing a block comment or documentation (" * ...") is aligned, not indented.
            if (width > 0 && width < line.Length && line[width] == '*') continue;
            if (width > 0) spaces++;
            var step = width - previous;
            if (step is 2 or 3 or 4 or 8) steps[step] = steps.GetValueOrDefault(step) + 1;
            previous = width;
        }
        int? size = steps.Count == 0 ? null : steps.OrderByDescending(pair => pair.Value).ThenByDescending(pair => pair.Key).First().Key;
        return (spaces, tabs, size);
    }

    /// <summary>
    /// The text of the new file. <paramref name="defaultSize"/>, <paramref name="defaultSpaces"/>,
    /// <paramref name="trimTrailingWhitespace"/> and <paramref name="finalNewline"/> are the editor settings; the files win
    /// where they agree on something else.
    /// </summary>
    public static string Create(IReadOnlyList<(string Path, string Text)> files, int defaultSize, bool defaultSpaces, bool trimTrailingWhitespace, bool finalNewline)
    {
        var all = Detect(files.Select(file => file.Text));
        bool useSpaces = all.UseSpaces ?? defaultSpaces;
        int size = all.IndentSize ?? defaultSize;
        var lineEnding = all.LineEnding ?? (OperatingSystem.IsWindows() ? "\r\n" : "\n");
        var newline = lineEnding;
        var text = new StringBuilder();
        void Line(string value = "") => text.Append(value).Append(newline);
        Line("# Editor settings for this solution. Editors that support EditorConfig (https://editorconfig.org) follow them.");
        Line("# Written by WpfStudio from its editor settings and how the existing files are laid out.");
        Line("root = true");
        Line();
        Line("[*]");
        Line("indent_style = " + (useSpaces ? "space" : "tab"));
        Line("indent_size = " + size);
        if (!useSpaces) Line("tab_width = " + size);
        Line("end_of_line = " + (lineEnding switch { "\r\n" => "crlf", "\r" => "cr", _ => "lf" }));
        Line("insert_final_newline = " + ((all.FinalNewline ?? finalNewline) ? "true" : "false"));
        Line("trim_trailing_whitespace = " + (trimTrailingWhitespace ? "true" : "false"));
        foreach (var (glob, extensions) in Groups)
        {
            var group = Detect(files.Where(file => extensions.Contains(Path.GetExtension(file.Path), StringComparer.OrdinalIgnoreCase)).Select(file => file.Text));
            if (group.Files == 0) continue;
            var groupSpaces = group.UseSpaces ?? useSpaces;
            var groupSize = group.IndentSize ?? size;
            if (groupSpaces == useSpaces && groupSize == size) continue;
            Line();
            Line($"[{glob}]");
            if (groupSpaces != useSpaces) Line("indent_style = " + (groupSpaces ? "space" : "tab"));
            if (groupSize != size) Line("indent_size = " + groupSize);
        }
        if (trimTrailingWhitespace)
        {
            // Two trailing spaces are a line break in Markdown.
            Line();
            Line("[*.md]");
            Line("trim_trailing_whitespace = false");
        }
        return text.ToString();
    }
}
