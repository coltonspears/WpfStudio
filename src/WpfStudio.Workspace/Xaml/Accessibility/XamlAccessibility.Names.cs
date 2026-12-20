using WpfStudio.Core.Accessibility;
using static WpfStudio.Workspace.Xaml.XamlInspections;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

internal static partial class XamlAccessibility
{
    internal static readonly string[] NamedControls = ["Button", "ToggleButton", "RepeatButton", "CheckBox", "RadioButton", "MenuItem", "TabItem", "Hyperlink"];
    internal static readonly string[] Inputs = ["TextBox", "PasswordBox", "ComboBox", "Slider", "DatePicker", "ListBox", "ProgressBar"];

    private static readonly string[] Columns = ["GridViewColumn", "DataGridTextColumn", "DataGridCheckBoxColumn", "DataGridComboBoxColumn", "DataGridTemplateColumn",
        "DataGridHyperlinkColumn", "DataGridBoundColumn", "DataGridColumn"];

    /// <summary>Whether content gives its control a name a screen reader reads.</summary>
    internal enum Naming { Named, Unnamed, Unknown }

    // ------------------------------------------------------------------ WSA001

    private static IEnumerable<(Element, Finding)> MissingNames(Document document)
    {
        foreach (var element in document.OfKind(NamedControls))
        {
            if (IsResource(element) || IsDecorative(element) || HasAutomationName(element)) continue;
            var kind = document.Kind(element)!;
            var naming = ControlNaming(document, element, kind, out bool empty);
            if (naming != Naming.Unnamed) continue;
            yield return (element, At(AccessibilityRules.MissingName, empty
                ? $"A screen reader announces this {Words(kind)} without a name: it is empty. Add AutomationProperties.Name."
                : $"A screen reader announces this {Words(kind)} without a name: its content has no text. Add AutomationProperties.Name.", element, "Info"));
        }
    }

    /// <summary>What a control's content, header or command says about its name.</summary>
    internal static Naming ControlNaming(Document document, Element element, string kind, out bool empty)
    {
        empty = false;
        bool headered = kind is "MenuItem" or "TabItem";
        if (Property(element, "Content") is { } content) return Literal(content.Value.Text);
        if (headered && Property(element, "Header") is { } header) return Literal(header.Value.Text);
        // A routed command names its menu item; a binding or a template may name any of them.
        if (kind == "MenuItem" && Property(element, "Command") is not null) return Naming.Unknown;
        if (headered && PropertyElement(element, "Header") is { } headerElement) return Of(document, headerElement, depth: 0);
        if (PropertyElement(element, "Content") is { } contentElement) return Of(document, contentElement, depth: 0);
        bool styled = Property(element, "Style") is not null || Property(element, "Template") is not null || Property(element, "ContentTemplate") is not null
            || Property(element, "ContentTemplateSelector") is not null || headered && (Property(element, "HeaderTemplate") is not null || Property(element, "HeaderTemplateSelector") is not null)
            || PropertyElement(element, "Template") is not null || PropertyElement(element, "ContentTemplate") is not null || PropertyElement(element, "Style") is not null;
        var children = Content(element).ToArray();
        if (children.Length == 0 && !element.HasSignificantText)
        {
            // Nothing at all. A style or template may fill it; so may a custom control's own style, or the control a template stands for.
            if (styled || document.IsCustom(element) || InControlTemplate(element) || kind == "MenuItem" && children.Length == 0 && Property(element, "ItemsSource") is not null) return Naming.Unknown;
            empty = true;
            return Naming.Unnamed;
        }
        // A menu item's children are its submenu, not its name.
        if (kind == "MenuItem") return Naming.Unknown;
        return Of(document, element, depth: 0);

        static Naming Literal(string value) => value.Trim().Length == 0 ? Naming.Unnamed : IsGlyphText(value) ? Naming.Unnamed : Naming.Named;
    }

    /// <summary>What the text and the content children of <paramref name="holder"/> add up to.</summary>
    private static Naming Of(Document document, Element holder, int depth)
    {
        if (depth > 32) return Naming.Unknown;
        if (holder.HasSignificantText)
        {
            var inner = InnerText(holder, document.Text);
            if (inner is null) return Naming.Named;
            if (!IsGlyphText(inner) && !IsIconFont(holder)) return Naming.Named;
        }
        var result = Naming.Unnamed;
        foreach (var child in Content(holder))
        {
            var naming = ChildNaming(document, child, depth + 1);
            if (naming == Naming.Named) return Naming.Named;
            if (naming == Naming.Unknown) result = Naming.Unknown;
        }
        return result;
    }

    private static readonly HashSet<string> Visuals = new(StringComparer.Ordinal)
        { "Image", "Path", "Ellipse", "Rectangle", "Line", "Polyline", "Polygon", "Canvas", "Viewbox", "Border", "Grid", "StackPanel", "DockPanel", "WrapPanel", "UniformGrid", "InlineUIContainer", "Span", "Bold", "Italic", "Underline" };

    private static Naming ChildNaming(Document document, Element child, int depth)
    {
        if (HasAutomationName(child)) return Naming.Named;
        if (NamespaceOf(child) != Presentation) return Naming.Unknown;
        switch (child.LocalName)
        {
            case "Run":
                return Property(child, "Text") is { } run ? (IsGlyphText(run.Value.Text) || IsIconFont(child) ? Naming.Unnamed : Naming.Named) : Of(document, child, depth);
            case "AccessText" or "Label" or "ContentPresenter" or "TextBox":
                return Naming.Named;
            case "LineBreak":
                return Naming.Unnamed;
            case "TextBlock":
                if (Property(child, "Text") is { } value)
                    return value.Value.Text.Trim().Length == 0 ? Naming.Unnamed : IsMarkup(value.Value.Text) ? (IsIconFont(child) ? Naming.Unknown : Naming.Named)
                        : IsGlyphText(value.Value.Text) || IsIconFont(child) ? Naming.Unnamed : Naming.Named;
                return Of(document, child, depth);
            default:
                return Visuals.Contains(child.LocalName) ? Of(document, child, depth) : Naming.Unknown;
        }
    }

    /// <summary>Text made only of private-use characters: an icon font's glyphs, which a screen reader reads as nothing or as noise.</summary>
    internal static bool IsGlyphText(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0 || IsMarkup(trimmed)) return false;
        var decoded = System.Net.WebUtility.HtmlDecode(trimmed);
        return decoded.All(c => c is >= '\uE000' and <= '\uF8FF' || char.IsWhiteSpace(c));
    }

    private static bool IsIconFont(Element element) => Property(element, "FontFamily")?.Value.Text is { } family
        && (family.Contains("MDL2", StringComparison.OrdinalIgnoreCase) || family.Contains("Fluent Icons", StringComparison.OrdinalIgnoreCase)
            || family.Contains("Symbol", StringComparison.OrdinalIgnoreCase) || family.Contains("Awesome", StringComparison.OrdinalIgnoreCase)
            || family.Contains("Icons", StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ WSA002

    private static IEnumerable<(Element, Finding)> UnlabeledInputs(Document document)
    {
        var (targets, uncertain) = LabelTargets(document);
        foreach (var element in document.OfKind(Inputs))
        {
            if (IsResource(element) || IsDecorative(element) || HasAutomationName(element) || InControlTemplate(element) || InColumn(element)) continue;
            var name = NameOf(element);
            if (name is not null && (targets.Contains(name) || uncertain)) continue;
            // A custom input's own template may carry its label (a header or a floating hint).
            if (document.IsCustom(element)) continue;
            var kind = document.Kind(element)!;
            yield return (element, At(AccessibilityRules.UnlabeledInput,
                $"A screen reader cannot say what this {Words(kind)} is for: no label names it. Add AutomationProperties.Name, or a LabeledBy pointing at its label.", element, "Info"));
        }
    }

    /// <summary>The names Labels in this file point at. Uncertain when some Target cannot be read without running the markup.</summary>
    internal static (HashSet<string> Names, bool Uncertain) LabelTargets(Document document)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        bool uncertain = false;
        foreach (var label in document.OfKind("Label"))
        {
            if (Property(label, "Target") is { } target)
            {
                if (TargetName(label, target.Value.Text) is { } name) names.Add(name);
                else uncertain = true;
            }
            else if (PropertyElement(label, "Target") is not null) uncertain = true;
        }
        return (names, uncertain);
    }

    /// <summary>The element a Target names: a plain name, <c>{Binding ElementName=x}</c> or <c>{x:Reference x}</c>.</summary>
    internal static string? TargetName(Element owner, string value)
    {
        if (!IsMarkup(value)) return value.Trim() is { Length: > 0 } plain && plain.All(c => char.IsLetterOrDigit(c) || c == '_') ? plain : null;
        if (ParseExtension(value) is not { IsComplete: true } extension) return null;
        if (IsExtension(owner, extension, Presentation, "Binding"))
            return extension.Arguments.Count == 1 && extension.Argument("ElementName") is { } elementName ? elementName.Value.Trim() : null;
        if (IsExtension(owner, extension, Language, "Reference"))
            return (extension.Argument("Name") ?? extension.Positional)?.Value.Trim();
        return null;
    }

    private static bool InColumn(Element element)
    {
        for (var parent = element.Parent; parent is not null; parent = parent.Parent)
            if (Columns.Contains(parent.LocalName) || parent.LocalName.StartsWith("DataGrid", StringComparison.Ordinal) && parent.LocalName.Contains("Column", StringComparison.Ordinal)
                || parent.LocalName.StartsWith("GridViewColumn.", StringComparison.Ordinal)) return true;
        return false;
    }

    // ------------------------------------------------------------------ WSA003

    private static IEnumerable<(Element, Finding)> AccessKeysWithoutTarget(Document document)
    {
        foreach (var label in document.OfKind("Label"))
        {
            if (IsResource(label) || Property(label, "Target") is not null || PropertyElement(label, "Target") is not null) continue;
            if (KeyText(document, label) is not { } key || AccessKey(key.Text, out _) is not { } letter) continue;
            yield return (label, At(AccessibilityRules.AccessKeyWithoutTarget,
                $"Alt+{letter} does nothing: this Label has no Target. Set Target to the control it labels.", label, "Info"));
        }
    }

    // ------------------------------------------------------------------ WSA004

    private static IEnumerable<(Element, Finding)> UnnamedImages(Document document)
    {
        foreach (var image in document.OfKind("Image"))
        {
            if (IsResource(image) || IsDecorative(image) || HasAutomationName(image) || InTemplate(image) || document.IsCustom(image)) continue;
            // Inside a button, a label or a list item, the control is what is named (WSA001 asks for that).
            bool inControl = false;
            for (var parent = image.Parent; parent is not null && !inControl; parent = parent.Parent)
                inControl = document.Kind(parent) is { } kind && (NamedControls.Contains(kind) || kind is "Label" or "ListBoxItem" or "ComboBoxItem" or "TreeViewItem" or "ListViewItem" or "Expander" or "GroupBox" or "ToolTip");
            if (inControl) continue;
            yield return (image, At(AccessibilityRules.UnnamedImage,
                "A screen reader announces this only as \"image\". Add AutomationProperties.Name, or AutomationProperties.AccessibilityView=\"Raw\" if it is decoration.", image, "Info"));
        }
    }

    // ------------------------------------------------------------------ WSA010

    private static IEnumerable<(Element, Finding)> MissingColumnHeaders(Document document)
    {
        foreach (var column in document.OfKind(Columns))
        {
            if (IsResource(column)) continue;
            if (Property(column, "Header") is { } header && header.Value.Text.Trim().Length > 0) continue;
            if (Property(column, "Header") is null && (PropertyElement(column, "Header") is not null || Property(column, "HeaderTemplate") is not null
                || Property(column, "HeaderTemplateSelector") is not null || Property(column, "HeaderStyle") is not null || PropertyElement(column, "HeaderTemplate") is not null
                || PropertyElement(column, "HeaderStyle") is not null || HasAutomationName(column) || document.IsCustom(column))) continue;
            yield return (column, At(AccessibilityRules.MissingColumnHeader,
                "A screen reader cannot say what this column holds: it has no header. Add a Header.", column, "Info"));
        }
    }

    // ------------------------------------------------------------------ Shared: the text an access key is written in

    /// <summary>Where a control's literal text is: an attribute value, the element's own text, or an AccessText inside it.</summary>
    internal sealed record KeySource(string Text, int Start, bool Mapped, XamlSyntax.Attribute? Attribute);

    /// <summary>The literal text of a control's content or header, where an access key is written. Null when it is bound or absent.</summary>
    internal static KeySource? KeyText(Document document, Element element)
    {
        var kind = document.Kind(element);
        var attribute = kind is "MenuItem" or "TabItem" or "Expander" or "GroupBox" ? Property(element, "Header") : Property(element, "Content");
        if (attribute is not null)
            return IsMarkup(attribute.Value.Text) ? null : new(attribute.Value.Text, attribute.ValueStart, attribute.Value.Text.Length == attribute.ValueEnd - attribute.ValueStart, attribute);
        if (Content(element).FirstOrDefault() is { } first && first.LocalName == "AccessText" && NamespaceOf(first) == Presentation && Content(element).Count() == 1)
        {
            if (Property(first, "Text") is { } accessText)
                return IsMarkup(accessText.Value.Text) ? null : new(accessText.Value.Text, accessText.ValueStart, accessText.Value.Text.Length == accessText.ValueEnd - accessText.ValueStart, accessText);
            return Inner(first);
        }
        return Content(element).Any() ? null : Inner(element);

        KeySource? Inner(Element holder)
        {
            if (holder.Children.Count > 0 || holder.EndTagStart is not { } end || !holder.HasSignificantText) return null;
            var raw = document.Text[holder.StartTagEnd..end];
            if (raw.Contains('<') || raw.Contains('&')) return null;
            int lead = raw.Length - raw.TrimStart().Length;
            return new(raw.Trim(), holder.StartTagEnd + lead, true, null);
        }
    }
}
