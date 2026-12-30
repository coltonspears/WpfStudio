using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Features.Documents;

namespace WpfStudio.App.Controls;

/// <summary>Maps file names to the AvalonEdit highlighting definitions shared by editors, diffs and previews, in the theme's colours.</summary>
public static partial class SyntaxHighlightingSelector
{
    private static readonly HashSet<string> Themed = [];

    /// <summary>The colours whose names do not say by themselves what they are, by definition. The rest go by <see cref="KeyFor"/>.</summary>
    private static readonly Dictionary<string, Dictionary<string, string>> Colors = new()
    {
        // A method that is called has the colour the language worker gives it a moment later.
        ["C#"] = new() { ["MethodCall"] = "SyntaxMethod", ["StringInterpolation"] = "TextBrush", ["TrueFalse"] = "SyntaxKeyword", ["Preprocessor"] = "SyntaxComment" },
        ["Json"] = new() { ["FieldName"] = "SyntaxAttribute" },
        ["MarkDown"] = new() { ["Heading"] = "SyntaxKeyword", ["Emphasis"] = "TextBrush", ["StrongEmphasis"] = "TextBrush", ["Code"] = "SyntaxString", ["BlockQuote"] = "SyntaxComment", ["Link"] = "SyntaxAttribute", ["Image"] = "SyntaxAttribute", ["LineBreak"] = "TextBrush" },
        ["PowerShell"] = new() { ["Punctuation"] = "TextBrush", ["Variable"] = "SyntaxAttribute", ["Command"] = "SyntaxMethod", ["Operators"] = "SyntaxKeyword" },
        ["HTML"] = new() { ["Slash"] = "TextBrush", ["Assignment"] = "TextBrush", ["Entities"] = "SyntaxNumber", ["EntityReference"] = "SyntaxNumber" },
        ["CSS"] = new() { ["Selector"] = "SyntaxType", ["Class"] = "SyntaxType", ["Property"] = "SyntaxAttribute", ["CurlyBraces"] = "TextBrush", ["Colon"] = "TextBrush" },
        [OwnHighlighting.IntermediateLanguage] = new() { ["Instruction"] = "SyntaxMethod", ["Label"] = "SubtleBrush", ["Assembly"] = "SubtleBrush" },
        [OwnHighlighting.Solution] = new() { ["Section"] = "SyntaxType", ["Name"] = "SyntaxString", ["Identifier"] = "SyntaxComment", ["Setting"] = "SyntaxAttribute", ["Version"] = "SyntaxNumber" }
    };

    public static IHighlightingDefinition? For(string? path) => Definition(FileTypes.For(path).Highlighting);

    /// <summary>A definition by its own name, its colours following the theme from the first time it is asked for.</summary>
    public static IHighlightingDefinition? Definition(string? name)
    {
        if (name is null) return null;
        var definition = OwnHighlighting.For(name) ?? HighlightingManager.Instance.GetDefinition(name);
        // Only those in use are read: the library parses a definition when its colours are first touched.
        if (definition is not null) lock (Themed) if (Themed.Add(name)) ApplyTheme(name, definition);
        return definition;
    }

    private static void ApplyTheme(string name, IHighlightingDefinition definition)
    {
        var known = Colors.GetValueOrDefault(name);
        foreach (var color in definition.NamedHighlightingColors.Where(color => !color.IsFrozen))
        {
            color.Foreground = new ResourceHighlightingBrush(known?.GetValueOrDefault(color.Name ?? "") ?? KeyFor(color.Name ?? ""));
            // Markdown marks a line break's trailing spaces in light grey, a white bar on the dark theme.
            if (color.Background is not null) color.Background = null;
            // The library sets some keywords in bold and others not. In Markdown the weight is what the text says.
            if (name != "MarkDown") color.FontWeight = null;
        }
        // Some definitions paint words such as TODO and HACK pure red or yellow wherever a comment has them. The editor marks real
        // task comments itself, in the theme's colours.
        definition.GetNamedRuleSet("CommentMarkerSet")?.Rules.Clear();
        // The library's C# is older than these. Each is a keyword only in its place, and a name like any other elsewhere.
        if (name == "C#") definition.MainRuleSet.Rules.Insert(0, new HighlightingRule { Regex = NewerKeywords(), Color = definition.GetNamedColor("Keywords") });

        // Punctuation has the colour of plain text. Painting it as well would cut => in two, since = is not in the library's rule, and a
        // font can only draw a ligature within one piece of text.
        if (name == "C#")
        {
            definition.GetNamedColor("Punctuation").Foreground = null;
        }
    }

    private static string KeyFor(string color)
    {
        var label = color.ToLowerInvariant();
        // By name alone the keywords of value types would be values, and those of types be types.
        if (label.Contains("keyword")) return "SyntaxKeyword";
        if (label.Contains("punctuation")) return "TextBrush";
        return label.Contains("comment") ? "SyntaxComment" : label.Contains("string") || label.Contains("char") || label.Contains("value") ? "SyntaxString" : label.Contains("number") || label.Contains("digit") ? "SyntaxNumber" : label.Contains("type") || label.Contains("tag") ? "SyntaxType" : label.Contains("attribute") ? "SyntaxAttribute" : "SyntaxKeyword";
    }

    [GeneratedRegex("""
        \b(?:
            record(?=\s+(?:class\b|struct\b|[A-Z_]))
          | init(?=\s*(?:;|\{|=>))
          | with(?=\s*\{)
          | (?:required|scoped|file)(?=\s+[A-Za-z_])
          | (?:and|or|not)(?=\s+(?:not\b|null\b|[A-Z<>"'\d(]))
          | (?:nint|nuint|notnull|unmanaged)\b
        )
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.ExplicitCapture)]
    private static partial Regex NewerKeywords();

    private sealed class ResourceHighlightingBrush(string key) : HighlightingBrush
    {
        public override string ToString() => key;
        public override Brush GetBrush(ITextRunConstructionContext context) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.SteelBlue;
    }
}
