using System.Text.Json;
using System.Text.RegularExpressions;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Wpf.XamlToolbox;

/// <summary>A row of the palette: the entry and the heading it is listed under.</summary>
public sealed record XamlToolboxMatch(XamlToolboxControl Control, string Group);

/// <summary>Filters and orders the palette's entries, and finds the controls a project declares itself.</summary>
public static partial class XamlToolboxSearch
{
    public const string RecentGroup = "Recently used";
    private const int RecentShown = 6;

    /// <summary>
    /// With no query: the recently used entries, then every other entry under its category. With a query: the entries every
    /// word of it matches, recently used ones first, then by category, the category with the best match first.
    /// </summary>
    public static IReadOnlyList<XamlToolboxMatch> Rank(IReadOnlyList<XamlToolboxControl> controls, string? query, IReadOnlyList<string> recent)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var recentRank = recent.Select((id, index) => (id, index)).GroupBy(pair => pair.id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First().index, StringComparer.Ordinal);
        var scored = controls.Select((control, order) => (Control: control, Order: order, Score: Score(control, words))).Where(entry => entry.Score >= 0).ToArray();
        var recentMatches = scored.Where(entry => recentRank.ContainsKey(entry.Control.Id)).OrderBy(entry => recentRank[entry.Control.Id]).Take(words.Length == 0 ? RecentShown : int.MaxValue).ToArray();
        var shownAsRecent = recentMatches.Select(entry => entry.Control.Id).ToHashSet(StringComparer.Ordinal);
        var rest = scored.Where(entry => !shownAsRecent.Contains(entry.Control.Id))
            .GroupBy(entry => entry.Control.Category)
            .OrderBy(group => words.Length == 0 ? 0 : group.Min(entry => entry.Score)).ThenBy(group => group.Key)
            .SelectMany(group => group.OrderBy(entry => words.Length == 0 ? 0 : entry.Score).ThenBy(entry => entry.Order));
        return [.. recentMatches.Select(entry => new XamlToolboxMatch(entry.Control, RecentGroup)), .. rest.Select(entry => new XamlToolboxMatch(entry.Control, entry.Control.CategoryLabel))];
    }

    /// <summary>
    /// How well every word matches, lower being better: 0 the title starts with it, 1 a word of the title does, 2 a keyword or the
    /// category does, 3 the title contains it, 4 the description does. -1 when a word matches nothing.
    /// </summary>
    public static int Score(XamlToolboxControl control, IReadOnlyList<string> words)
    {
        int worst = 0;
        foreach (var word in words)
        {
            int score = control.Title.StartsWith(word, StringComparison.OrdinalIgnoreCase) ? 0
                : WordStarts(control.Title, word) ? 1
                : WordStarts(control.Keywords, word) || control.CategoryLabel.StartsWith(word, StringComparison.OrdinalIgnoreCase) ? 2
                : control.Title.Contains(word, StringComparison.OrdinalIgnoreCase) ? 3
                : control.Description.Contains(word, StringComparison.OrdinalIgnoreCase) || control.Keywords.Contains(word, StringComparison.OrdinalIgnoreCase) ? 4 : -1;
            if (score < 0) return -1;
            worst = Math.Max(worst, score);
        }
        return worst;
    }

    private static bool WordStarts(string text, string word)
    {
        foreach (Match part in WordPattern().Matches(text))
            if (part.Value.StartsWith(word, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>
    /// The controls a project declares: the root of each of its UserControl XAML files, and each C# class deriving from a WPF
    /// element type (or from one of those classes) that has no XAML of its own. Windows and pages cannot be children, so they are left out.
    /// </summary>
    public static IReadOnlyList<XamlToolboxControl> ProjectControls(IEnumerable<WpfItem> items, IReadOnlyDictionary<string, string> texts, Func<string, bool> inProject)
    {
        var found = new Dictionary<string, XamlToolboxControl>(StringComparer.Ordinal);
        foreach (var item in items.Where(item => item.Kind == "UserControl" && inProject(item.Path) && item.Name.LastIndexOf('.') > 0))
        {
            var dot = item.Name.LastIndexOf('.');
            found[item.Name] = XamlToolboxCatalog.ProjectControl(item.Name[..dot], item.Name[(dot + 1)..], "User control");
        }
        var classes = new List<(string Namespace, string Name, string Base)>();
        foreach (var (path, text) in texts)
        {
            if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) || !inProject(path)) continue;
            if (NamespacePattern().Match(text) is not { Success: true } ns) continue;
            foreach (Match match in ClassPattern().Matches(text))
                if (!match.Groups["modifiers"].Value.Contains("abstract", StringComparison.Ordinal) && !match.Groups["modifiers"].Value.Contains("static", StringComparison.Ordinal))
                    classes.Add((ns.Groups[1].Value, match.Groups["name"].Value, match.Groups["base"].Value[(match.Groups["base"].Value.LastIndexOf('.') + 1)..]));
        }
        var controlNames = new HashSet<string>(ElementBases, StringComparer.Ordinal);
        // Two passes take in a class that derives from another class of the project.
        for (var pass = 0; pass < 2; pass++)
            foreach (var (ns, name, baseName) in classes)
                if (controlNames.Contains(baseName) && !found.ContainsKey(ns + "." + name) && baseName is not ("Window" or "Page" or "NavigationWindow"))
                {
                    found[ns + "." + name] = XamlToolboxCatalog.ProjectControl(ns, name, baseName == "UserControl" ? "User control" : "Custom control");
                    controlNames.Add(name);
                }
        return [.. found.Values.OrderBy(control => control.Title, StringComparer.Ordinal)];
    }

    private static readonly string[] ElementBases =
    [
        "Control", "ContentControl", "HeaderedContentControl", "ItemsControl", "HeaderedItemsControl", "Selector", "ListBox", "ComboBox", "UserControl",
        "Panel", "StackPanel", "Grid", "Canvas", "DockPanel", "WrapPanel", "VirtualizingPanel", "VirtualizingStackPanel", "Decorator", "Border",
        "FrameworkElement", "UIElement", "Shape", "ButtonBase", "Button", "ToggleButton", "TextBox", "TextBlock", "Image", "RangeBase", "Adorner"
    ];

    [GeneratedRegex(@"\b[A-Za-z]+")]
    private static partial Regex WordPattern();
    [GeneratedRegex(@"\bnamespace\s+([\w.]+)")]
    private static partial Regex NamespacePattern();
    [GeneratedRegex(@"(?<modifiers>(?:\b(?:public|internal|sealed|partial|abstract|static)\s+)*)\bclass\s+(?<name>\w+)\s*:\s*(?<base>[\w.]+)")]
    private static partial Regex ClassPattern();
}

/// <summary>The entries used last, the latest first, kept for the user across sessions in a small JSON file.</summary>
public sealed class XamlToolboxRecent(string path)
{
    public const int Capacity = 20;
    private List<string> _ids = [];

    public IReadOnlyList<string> Ids => _ids;

    /// <summary>Reads the file; a missing or damaged file is an empty list.</summary>
    public async Task LoadAsync(CancellationToken token = default)
    {
        try
        {
            if (!File.Exists(path)) return;
            await using var stream = SharedFile.OpenRead(path);
            _ids = (await JsonSerializer.DeserializeAsync<List<string>>(stream, cancellationToken: token).ConfigureAwait(false) ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).Take(Capacity).ToList();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) { _ids = []; }
    }

    /// <summary>Puts <paramref name="id"/> first and writes the list.</summary>
    public async Task UseAsync(string id, CancellationToken token = default)
    {
        _ids = [id, .. _ids.Where(existing => existing != id).Take(Capacity - 1)];
        var snapshot = _ids.ToArray();
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(snapshot), token).ConfigureAwait(false);
    }
}
