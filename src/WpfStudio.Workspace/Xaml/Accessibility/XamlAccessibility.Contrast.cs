using System.Globalization;
using System.Runtime.CompilerServices;
using WpfStudio.Core.Accessibility;
using static WpfStudio.Workspace.Xaml.XamlInspections;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

internal static partial class XamlAccessibility
{
    private static readonly string[] TextShowing = ["TextBlock", "Label", "TextBox"];
    private static readonly string[] ButtonLike = ["Button", "ToggleButton", "RepeatButton", "CheckBox", "RadioButton"];
    private static readonly HashSet<string> BoldWeights = new(StringComparer.OrdinalIgnoreCase) { "Bold", "ExtraBold", "UltraBold", "Black", "Heavy", "ExtraBlack", "UltraBlack" };

    /// <summary>One colour a brush can have, and the theme dictionary it comes from when it depends on the theme.</summary>
    internal readonly record struct Shade(XamlColor Color, string? Theme);

    // ------------------------------------------------------------------ WSA009

    private static IEnumerable<(Element, Finding)> LowContrast(Document document)
    {
        foreach (var element in document.OfKind([.. TextShowing, .. ButtonLike]))
        {
            // The text is drawn in the element's own foreground. Implicit styles may set one where none is written, so only a written one is judged.
            var foreground = Brush(document, element, "Foreground");
            if (foreground is null || IsResource(element) || InTemplate(element) || IsHidden(element)) continue;
            var kind = document.Kind(element)!;
            if (!ShowsText(document, element, kind)) continue;
            // A button's template paints its own background unless one is written on the button.
            var background = ButtonLike.Contains(kind) ? Brush(document, element, "Background") is { } own ? new Written(element, own) : null : Background(document, element);
            if (background is not { } found || Translucent(element)) continue;
            var fore = Shades(document, element, foreground.Value);
            var back = Shades(document, found.Owner, found.Value);
            if (fore is null || back is null || fore.Count == 0 || back.Count == 0) continue;
            if (Worst(fore, back) is not { } worst || worst.Ratio >= WcagContrast.TextMinimum) continue;
            var (size, bold) = Font(element);
            double minimum = WcagContrast.Minimum(size, bold);
            if (worst.Ratio >= minimum) continue;
            var theme = worst.Theme is { } name ? $" in {Path.GetFileName(name)}" : "";
            var severity = worst.Ratio < WcagContrast.LargeTextMinimum ? "Warning" : "Info";
            var position = Property(element, "Foreground") is { } attribute ? At(AccessibilityRules.LowContrast, "", attribute, severity) : At(AccessibilityRules.LowContrast, "", element, severity);
            yield return (element, position with { Message =
                $"Text contrast is {WcagContrast.Format(worst.Ratio)} ({worst.Fore} on {worst.Back}){theme}, below the {WcagContrast.Format(minimum)} {(minimum < WcagContrast.TextMinimum ? "large" : "normal")} text needs. Darken the text or lighten the background." });
        }
    }

    private sealed record Pair(double Ratio, XamlColor Fore, XamlColor Back, string? Theme);

    /// <summary>The worst pairing. Colours of one theme are paired with each other when both sides depend on the theme.</summary>
    private static Pair? Worst(IReadOnlyList<Shade> fore, IReadOnlyList<Shade> back)
    {
        bool themed = fore.Any(shade => shade.Theme is not null) && back.Any(shade => shade.Theme is not null) && (fore.Count > 1 || back.Count > 1);
        Pair? worst = null;
        foreach (var f in fore)
        foreach (var b in back)
        {
            if (themed && f.Theme is not null && b.Theme is not null && !string.Equals(f.Theme, b.Theme, StringComparison.OrdinalIgnoreCase)) continue;
            var ratio = WcagContrast.Ratio(f.Color, b.Color);
            if (worst is null || ratio < worst.Ratio) worst = new(ratio, f.Color, b.Color, f.Theme ?? b.Theme);
        }
        return worst;
    }

    private static bool ShowsText(Document document, Element element, string kind)
    {
        if (kind == "TextBox") return true;
        if (kind == "TextBlock")
            return Property(element, "Text") is { } text ? text.Value.Text.Trim().Length > 0 && !IsGlyphText(text.Value.Text) : element.HasSignificantText || Content(element).Any(child => child.LocalName == "Run");
        // A label or button shows text when its content is a string; elements as content are judged on their own.
        return Property(element, "Content") is { } content ? content.Value.Text.Trim().Length > 0 && !IsGlyphText(content.Value.Text)
            : element.HasSignificantText && !Content(element).Any();
    }

    /// <summary>Anything between the text and its background that is see-through makes the colours on screen unknown.</summary>
    private static bool Translucent(Element element)
    {
        for (var current = element; current is not null; current = current.Parent)
            if (Property(current, "Opacity") is { } opacity && !(double.TryParse(opacity.Value.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value >= 1)
                || PropertyElement(current, "OpacityMask") is not null || Property(current, "OpacityMask") is not null) return true;
        return false;
    }

    /// <summary>The size and boldness the text is drawn at, as far as the markup writes them; 12 and normal otherwise.</summary>
    private static (double Size, bool Bold) Font(Element element)
    {
        double? size = null;
        bool? bold = null;
        for (var current = element; current is not null && (size is null || bold is null); current = current.Parent)
        {
            if (current.LocalName.Contains('.')) continue;
            if (size is null && (Property(current, "FontSize") ?? Property(current, "TextElement.FontSize") ?? Property(current, "TextBlock.FontSize")) is { } fontSize)
                size = double.TryParse(fontSize.Value.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 12;
            if (bold is null && (Property(current, "FontWeight") ?? Property(current, "TextElement.FontWeight") ?? Property(current, "TextBlock.FontWeight")) is { } weight)
                bold = BoldWeights.Contains(weight.Value.Text.Trim());
        }
        return (size ?? 12, bold ?? false);
    }

    /// <summary>A brush written on an element: an attribute value, or a property element holding one SolidColorBrush.</summary>
    private readonly record struct Written(Element Owner, BrushValue Value);
    internal readonly record struct BrushValue(string? Text, Element? Inline);

    private static BrushValue? Brush(Document document, Element element, string property)
    {
        if (Property(element, property) is { } attribute) return new BrushValue(attribute.Value.Text, null);
        if (PropertyElement(element, property) is { } holder) return Content(holder).Count() == 1 ? new BrushValue(null, Content(holder).Single()) : new BrushValue(null, null);
        return null;
    }

    /// <summary>
    /// The nearest background behind an element: its own, or its parents'. A transparent one is looked through. The search stops,
    /// unknown, at a template, a popup, or a control that draws its own background.
    /// </summary>
    private static Written? Background(Document document, Element element)
    {
        for (var current = element; current is not null; current = current.Parent)
        {
            if (current.LocalName.Contains('.'))
            {
                if (current.LocalName.EndsWith(".Resources", StringComparison.Ordinal)) return null;
                continue;
            }
            if (TemplateKinds.Contains(current.LocalName) || current.LocalName is "Popup" or "ToolTip" or "ContextMenu") return null;
            if (Brush(document, current, "Background") is { } brush)
            {
                // Transparent is looked through; any other partly see-through colour makes the result unknown.
                if (brush.Text is { } literal && !IsMarkup(literal) && WcagContrast.TryParse(literal, out var color) && color.A == 0) continue;
                return new Written(current, brush);
            }
            var kind = document.Kind(current);
            if (current != element && (kind is null || ButtonLike.Contains(kind) || kind is "ListBoxItem" or "ComboBoxItem" or "TabItem" or "Expander" or "GroupBox" or "ScrollViewer" or "ContentControl" or "ItemsControl" or "ListBox" or "ComboBox" or "TabControl" or "DataGrid" or "Window" or "UserControl" or "Page")) return null;
            if (current == element && kind is "TextBox") return null;
        }
        return null;
    }

    /// <summary>Every colour a written brush can be, or null when one of them cannot be known.</summary>
    private static List<Shade>? Shades(Document document, Element owner, BrushValue value)
    {
        if (value.Inline is { } inline) return BrushElement(document, inline, document.Text, null, depth: 0);
        if (value.Text is not { } text) return null;
        if (!IsMarkup(text)) return WcagContrast.TryParse(text, out var color) && color.IsOpaque ? [new(color, null)] : null;
        return Resource(document, owner, text, depth: 0);
    }

    /// <summary>The colours a StaticResource or DynamicResource reference stands for, by the resource index.</summary>
    private static List<Shade>? Resource(Document document, Element owner, string reference, int depth)
    {
        if (depth > 8 || ParseExtension(reference) is not { IsComplete: true } extension) return null;
        bool dynamic = IsExtension(owner, extension, Presentation, "DynamicResource");
        if (!dynamic && !IsExtension(owner, extension, Presentation, "StaticResource")) return null;
        if ((extension.Argument("ResourceKey") ?? extension.Positional)?.Value.Trim() is not { Length: > 0 } key || IsMarkup(key)) return null;
        if (document.Context.Graph is not { } graph) return null;
        // A dynamic reference may be declared after its use; a stand-in origin outside the document skips the forward-reference check.
        var found = graph.Lookup(owner, key, reference: dynamic ? new Element("Origin", null, int.MaxValue) : null);
        var shades = new List<Shade>();
        if (found.Value is { } value)
        {
            if (DocumentText(document, graph, value) is not { } text || BrushElement(document, value, text, null, depth + 1) is not { } resolved) return null;
            shades.AddRange(resolved);
        }
        else if (found.Unknown || !dynamic) return null;
        // A theme swaps dictionaries at run time: every dictionary of the project that declares the key is a colour it can have.
        if (dynamic && Themes(document, key) is { Count: > 0 } themed)
        {
            if (themed.Any(entry => entry.Shades is null)) return null;
            var fromThemes = themed.SelectMany(entry => entry.Shades!).ToList();
            // The statically merged one is one of the themes; it is kept under its theme's name.
            shades = [.. fromThemes, .. shades.Where(shade => !fromThemes.Any(theme => theme.Color == shade.Color))];
        }
        return shades.Count == 0 ? null : shades;
    }

    private static string? DocumentText(Document document, XamlResourceGraph graph, Element value)
    {
        var root = value;
        while (root.Parent is not null) root = root.Parent;
        if (document.Elements.Count > 0 && ReferenceEquals(root, document.Elements[0])) return document.Text;
        if (graph.DeclarationPath(value) is not { } path || document.Context.Resources is not { } resources) return null;
        var normalized = XamlResourceIndex.NormalizePhysicalPath(path);
        return resources.Documents.FirstOrDefault(candidate => candidate.Text is not null
            && string.Equals(XamlResourceIndex.NormalizePhysicalPath(candidate.Path), normalized, StringComparison.OrdinalIgnoreCase))?.Text;
    }

    /// <summary>A brush or colour declaration: a SolidColorBrush with a known, opaque colour, or a Color.</summary>
    private static List<Shade>? BrushElement(Document document, Element element, string text, string? theme, int depth)
    {
        if (NamespaceOf(element) != Presentation) return null;
        switch (element.LocalName)
        {
            case "SolidColorBrush":
                if (Property(element, "Opacity") is { } opacity && !(double.TryParse(opacity.Value.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var level) && level >= 1)) return null;
                if (Property(element, "Color") is not { } color) return null;
                if (!IsMarkup(color.Value.Text)) return WcagContrast.TryParse(color.Value.Text, out var parsed) && parsed.IsOpaque ? [new(parsed, theme)] : null;
                // A theme declares its colours next to its brushes, and swaps both together.
                if (theme is not null) return depth < 4 && Sibling(element, color.Value.Text) is { } sibling ? BrushElement(document, sibling, text, theme, depth + 1) : null;
                return Resource(document, element, color.Value.Text, depth + 1);
            case "Color":
                return InnerText(element, text) is { } literal && WcagContrast.TryParse(literal, out var value) && value.IsOpaque ? [new(value, theme)] : null;
            default:
                return null;
        }
    }

    /// <summary>The entry of the same dictionary a resource reference names, for references inside a theme dictionary.</summary>
    private static Element? Sibling(Element element, string reference)
    {
        if (ParseExtension(reference) is not { IsComplete: true } extension || !(IsExtension(element, extension, Presentation, "StaticResource") || IsExtension(element, extension, Presentation, "DynamicResource"))) return null;
        var key = (extension.Argument("ResourceKey") ?? extension.Positional)?.Value.Trim();
        var dictionary = element.Parent;
        while (dictionary is not null && dictionary.LocalName != "ResourceDictionary") dictionary = dictionary.Parent;
        return key is null || dictionary is null ? null : dictionary.Children.FirstOrDefault(child => child.Attribute(Language, "Key")?.Value.Text == key);
    }

    /// <summary>The resource dictionaries of the project, read once per text.</summary>
    private static readonly ConditionalWeakTable<string, IReadOnlyList<Element>> ReadDictionaries = new();

    /// <summary>Every captured resource dictionary that declares <paramref name="key"/> at its top level, with the colours it gives it.</summary>
    private static List<(string Theme, List<Shade>? Shades)> Themes(Document document, string key)
    {
        var themes = new List<(string, List<Shade>?)>();
        if (document.Context.Resources is not { } resources) return themes;
        foreach (var candidate in resources.Documents)
        {
            document.Context.Token.ThrowIfCancellationRequested();
            if (candidate.Text is not { } text || text.Length > 1_000_000 || !text.Contains(key, StringComparison.Ordinal)) continue;
            var elements = ReadDictionaries.GetValue(text, value => Read(value, CancellationToken.None));
            if (elements.Count == 0 || elements[0].LocalName != "ResourceDictionary" || NamespaceOf(elements[0]) != Presentation) continue;
            var entry = elements[0].Children.FirstOrDefault(child => child.Attribute(Language, "Key")?.Value.Text == key);
            if (entry is null) continue;
            themes.Add((candidate.Path, BrushElement(document, entry, text, candidate.Path, depth: 1)));
            if (themes.Count > 16) break;
        }
        return themes;
    }
}
