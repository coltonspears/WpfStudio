using System.IO;

namespace Microsoft.VisualStudio.Imaging;

/// <summary>
/// Finds the icon of WpfStudio that fits a picture's name best.
/// </summary>
internal static class KnownImages
{
    // The first that is part of a name decides, so what is special comes before what is general.
    private static readonly Dictionary<string, string> s_words = new()
    {
        ["Warning"] = "Warning",
        ["Error"] = "Error",
        ["Invalid"] = "Error",
        ["Search"] = "Search",
        ["Find"] = "Search",
        ["Filter"] = "Filter",
        ["Delete"] = "Trash",
        ["Remove"] = "Trash",
        ["ClearWindow"] = "Trash",
        ["FolderClosed"] = "Folder",
        ["CheckedIn"] = "Lock",
        ["CheckedOut"] = "Pencil",
        ["Rename"] = "Pencil",
        ["Close"] = "Close",
        ["Cancel"] = "Close",
        ["Save"] = "Save",
        ["Copy"] = "Copy",
        ["Undo"] = "Undo",
        ["Refresh"] = "Refresh",
        ["Sync"] = "Refresh",
        ["Restart"] = "Restart",
        ["Settings"] = "Settings",
        ["Property"] = "Settings",
        ["Properties"] = "Settings",
        ["Configuration"] = "Settings",
        ["Options"] = "Settings",
        ["FolderOpened"] = "FolderOpen",
        ["Folder"] = "Folder",
        ["Add"] = "Plus",
        ["New"] = "NewFile",
        ["Breakpoint"] = "Bug",
        ["Debug"] = "Bug",
        ["Bug"] = "Bug",
        ["Run"] = "Play",
        ["Play"] = "Play",
        ["Start"] = "Play",
        ["Pause"] = "Pause",
        ["Stop"] = "Stop",
        ["Build"] = "Build",
        ["Test"] = "Flask",
        ["Git"] = "Git",
        ["Branch"] = "Git",
        ["Merge"] = "Git",
        ["Commit"] = "Commit",
        ["Compare"] = "Diff",
        ["Diff"] = "Diff",
        ["Database"] = "Database",
        ["SQL"] = "Database",
        ["Table"] = "Grid",
        ["Grid"] = "Grid",
        ["Column"] = "Grid",
        ["Row"] = "Grid",
        ["Package"] = "Package",
        ["NuGet"] = "Package",
        ["Library"] = "Package",
        ["Assembly"] = "Package",
        ["Project"] = "Package",
        ["XML"] = "Markup",
        ["HTML"] = "Markup",
        ["XAML"] = "Markup",
        ["Markup"] = "Markup",
        ["Class"] = "Braces",
        ["Interface"] = "Braces",
        ["Method"] = "Braces",
        ["Namespace"] = "Braces",
        ["Enumeration"] = "Braces",
        ["Structure"] = "Braces",
        ["Delegate"] = "Braces",
        ["Event"] = "Braces",
        ["Field"] = "Tag",
        ["Constant"] = "Tag",
        ["Tag"] = "Tag",
        ["Label"] = "Tag",
        ["Console"] = "Terminal",
        ["Terminal"] = "Terminal",
        ["Command"] = "Terminal",
        ["Output"] = "Output",
        ["Export"] = "Export",
        ["Upload"] = "Export",
        ["Link"] = "Link",
        ["Web"] = "Globe",
        ["Cloud"] = "Globe",
        ["Azure"] = "Globe",
        ["Browser"] = "Globe",
        ["Lock"] = "Lock",
        ["Key"] = "Shield",
        ["Security"] = "Shield",
        ["Certificate"] = "Shield",
        ["Clock"] = "Clock",
        ["Time"] = "Clock",
        ["History"] = "Clock",
        ["Calendar"] = "Clock",
        ["Pin"] = "Pin",
        ["Comment"] = "Chat",
        ["Feedback"] = "Chat",
        ["Image"] = "Image",
        ["Picture"] = "Image",
        ["Bitmap"] = "Image",
        ["Brush"] = "Image",
        ["Color"] = "Image",
        ["Tree"] = "Tree",
        ["Hierarchy"] = "Tree",
        ["List"] = "List",
        ["Order"] = "List",
        ["Visible"] = "Eye",
        ["Preview"] = "Eye",
        ["Help"] = "Question",
        ["Question"] = "Question",
        ["Information"] = "Info",
        ["Bulb"] = "Bulb",
        ["Suggestion"] = "Bulb",
        ["OK"] = "Check",
        ["Check"] = "Check",
        ["Up"] = "ArrowUp",
        ["Down"] = "ArrowDown",
        ["Previous"] = "ArrowLeft",
        ["Left"] = "ArrowLeft",
        ["Next"] = "ArrowRight",
        ["Right"] = "ArrowRight",
        ["Expand"] = "Expand",
        ["Collapse"] = "Collapse",
        ["Window"] = "Window",
        ["Dialog"] = "Window",
        ["Application"] = "Window",
        ["Document"] = "File",
        ["File"] = "File",
        ["Text"] = "Text",
        ["Edit"] = "Pencil"
    };

    private static readonly string[] s_endings = ["Public", "Private", "Protected", "Internal", "Friend", "Sealed", "Shortcut"];

    // What pictures of symbols are called, and what WpfStudio's lists call such a symbol.
    private static readonly Dictionary<string, string> s_kinds = new()
    {
        ["Class"] = "class",
        ["Type"] = "class",
        ["TypeDefinition"] = "class",
        ["Exception"] = "class",
        ["Union"] = "class",
        ["Module"] = "module",
        ["Structure"] = "struct",
        ["ValueType"] = "struct",
        ["Interface"] = "interface",
        ["Enumeration"] = "enum",
        ["EnumerationItem"] = "enum member",
        ["Delegate"] = "delegate",
        ["Method"] = "method",
        ["ExtensionMethod"] = "extension method",
        ["Operator"] = "operator",
        ["Property"] = "property",
        ["Field"] = "field",
        ["Constant"] = "constant",
        ["Event"] = "event",
        ["LocalVariable"] = "local",
        ["Parameter"] = "parameter",
        ["Namespace"] = "namespace",
        ["IntellisenseKeyword"] = "keyword",
        ["Snippet"] = "snippet"
    };

    private static readonly Lazy<string[][]> s_lines = new(Read);

    private static readonly Lazy<Dictionary<string, string>> s_glyphs = new(() => s_lines.Value
        .Where(line => line.Length > 1)
        .ToDictionary(line => line[0], line => line[1]));

    /// <summary>
    /// The names in the order of their numbers.
    /// </summary>
    public static IEnumerable<string> Names => s_lines.Value.Select(line => line[0]);

    /// <summary>
    /// The icon for a picture's number. Empty when none fits.
    /// </summary>
    /// <param name="id">The number, from 1.</param>
    public static string GlyphOf(int id)
    {
        return id > 0 && id <= s_lines.Value.Length ? GlyphOf(s_lines.Value[id - 1][0]) : "";
    }

    /// <summary>
    /// The icon for a picture's name. Empty when none fits.
    /// </summary>
    /// <param name="name">The name, such as AddClass.</param>
    public static string GlyphOf(string name)
    {
        if (s_glyphs.Value.TryGetValue(name, out var glyph))
        {
            return glyph;
        }

        return KindOf(name) is { } kind
            ? SymbolOf(kind)
            : s_words.FirstOrDefault(word => name.Contains(word.Key, StringComparison.Ordinal)).Value ?? "";
    }

    /// <summary>
    /// The kind of symbol that a picture stands for, such as "method". Null when it is another picture.
    /// </summary>
    /// <param name="id">The picture's number, from 1.</param>
    public static string KindOf(int id)
    {
        return id > 0 && id <= s_lines.Value.Length ? KindOf(s_lines.Value[id - 1][0]) : null;
    }

    private static string KindOf(string name)
    {
        var ending = s_endings.FirstOrDefault(name.EndsWith) ?? "";

        return s_kinds.GetValueOrDefault(name[..^ending.Length]);
    }

    // WpfStudio draws a module as a class everywhere.
    private static string SymbolOf(string kind) => kind == "module"
        ? "SymbolClass"
        : $"Symbol{System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(kind).Replace(" ", "")}";

    private static string[][] Read()
    {
        using var file = typeof(KnownImages).Assembly.GetManifestResourceStream("KnownImages.txt");
        using var reader = new StreamReader(file);

        return [.. reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim().Split(' '))];
    }
}
