using System.Text;
using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;
using WpfStudio.Core.Accessibility;
using static WpfStudio.Workspace.Xaml.XamlInspections;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

internal static partial class XamlAccessibility
{
    // Where an element sits in its panel, and whether it shows and can be used: the Button that wraps it takes these over.
    private static readonly string[] Layout = ["Grid.Row", "Grid.Column", "Grid.RowSpan", "Grid.ColumnSpan", "DockPanel.Dock", "Canvas.Left", "Canvas.Top", "Canvas.Right",
        "Canvas.Bottom", "Panel.ZIndex", "HorizontalAlignment", "VerticalAlignment", "Margin", "Visibility", "IsEnabled"];
    private static readonly string[] TypeWords = ["button", "btn", "box", "textbox", "image", "img", "icon", "label", "lbl", "txt", "tb", "cb", "cmb", "combo", "chk",
        "check", "checkbox", "rb", "radio", "toggle", "link", "hyperlink", "menu", "item", "tab", "progress", "bar", "slider", "picker", "list", "part"];

    /// <summary>
    /// The fixes for what is reported on the element whose start tag holds the caret. Each is one edit of this text, applied as one
    /// undo step. A rule the settings switch off offers nothing.
    /// </summary>
    public static IReadOnlyList<XamlCodeAction> GetCodeActions(IReadOnlyList<Element> elements, string path, string text, int position, long version,
        XamlAccessibilityContext context, CancellationToken token)
    {
        try { return [.. Actions(elements, path, text, position, version, context, token)]; }
        finally { Forget(); }
    }

    private static IEnumerable<XamlCodeAction> Actions(IReadOnlyList<Element> elements, string path, string text, int position, long version,
        XamlAccessibilityContext context, CancellationToken token)
    {
        if (!context.Settings.Enabled || elements.Count == 0) yield break;
        // The caret in a line's indentation means the element that line starts with.
        if (position < text.Length && IndentBefore(text, position) is not null) while (position < text.Length && text[position] is ' ' or '\t') position++;
        var element = elements.LastOrDefault(candidate => position >= candidate.Start && position <= candidate.StartTagEnd);
        if (element is null) yield break;
        var document = new Document(elements, text, context);
        var findings = Findings(document, token).Where(found => ReferenceEquals(found.Element, element)).Select(found => found.Finding).ToArray();
        XamlCodeAction Create(string title, IEnumerable<TextEdit> edits) => Action(title, path, text, version, edits);
        foreach (var finding in findings.DistinctBy(finding => finding.Id))
        {
            token.ThrowIfCancellationRequested();
            switch (finding.Id)
            {
                case AccessibilityRules.MissingName or AccessibilityRules.UnlabeledInput or AccessibilityRules.UnnamedImage:
                    if (finding.Id == AccessibilityRules.UnlabeledInput)
                        foreach (var action in LabelFixes(document, element, Create)) yield return action;
                    if (AddName(document, element) is { } named) yield return Create(named.Title, [named.Edit]);
                    break;
                case AccessibilityRules.AccessKeyWithoutTarget:
                    if (TargetFix(document, element) is { } target) yield return Create(target.Title, target.Edits);
                    break;
                case AccessibilityRules.DuplicateAccessKey:
                    if (FreeKeyFix(document, element) is { } free) yield return Create(free.Title, free.Edits);
                    break;
                case AccessibilityRules.MouseOnly:
                    if (ButtonFix(document, element) is { } button) yield return Create(button.Title, button.Edits);
                    break;
                case AccessibilityRules.FocusRemoved:
                    foreach (var property in new[] { "Focusable", "IsTabStop" })
                        if (Property(element, property) is { } attribute && IsFalse(attribute) && finding.Start == attribute.NameStart)
                            yield return Create($"Remove {property}=\"False\"", [Removal(text, attribute)]);
                    break;
            }
            yield return Create($"Ignore {finding.Id} here", [Ignore(text, element, finding.Id)]);
        }
    }

    /// <summary>Every finding with the element it is about, before suppression comments and with the settings' severities.</summary>
    private static IEnumerable<(Element Element, Finding Finding)> Findings(Document document, CancellationToken token)
    {
        if (document.Suppressions.File is { All: true }) yield break;
        foreach (var (rule, inspect) in Rules)
        {
            token.ThrowIfCancellationRequested();
            if (document.Context.Settings.LevelOf(rule) == AccessibilityLevel.Off) continue;
            foreach (var (element, finding) in inspect(document))
                if (!document.Suppressions.Silences(finding.Id, element) && document.Context.Settings.Severity(finding.Id, finding.Severity) is { } severity)
                    yield return (element, finding with { Severity = severity });
        }
    }

    // ------------------------------------------------------------------ Ignore here

    private static TextEdit Ignore(string text, Element element, string id)
    {
        var comment = $"<!-- a11y: ignore {id} -->";
        return IndentBefore(text, element.Start) is { } indent ? new(element.Start, 0, comment + NewLine(text) + indent) : new(element.Start, 0, comment + " ");
    }

    // ------------------------------------------------------------------ Names

    private sealed record Fix(string Title, IReadOnlyList<TextEdit> Edits);

    private static (string Title, TextEdit Edit)? AddName(Document document, Element element)
    {
        if (Prefixed(element, Presentation, "AutomationProperties.Name") is not { } attribute) return null;
        var name = SuggestedName(document, element);
        var title = name.Length == 0 ? "Add AutomationProperties.Name" : $"Add AutomationProperties.Name=\"{name}\"";
        // An empty name is reported as no name: fill it in, since a second attribute of the same name is not XAML.
        if (Property(element, "AutomationProperties.Name") is { } existing)
            return name.Length == 0 ? null : (title, new(existing.ValueStart, existing.ValueEnd - existing.ValueStart, Escape(name)));
        return (title, new(element.NameStart + element.NameLength, 0, $" {attribute}=\"{Escape(name)}\""));
    }

    /// <summary>A name from what the markup already says: the tooltip, the x:Name in words, the command, or the click handler.</summary>
    internal static string SuggestedName(Document document, Element element)
    {
        if (Property(element, "ToolTip") is { } tip && !IsMarkup(tip.Value.Text) && tip.Value.Text.Trim().Length > 0)
            return Cap(tip.Value.Text.Trim());
        if (NameOf(element) is { } name && Sentence(NameWords(name, stripTypes: true)) is { Length: > 0 } fromName) return fromName;
        if (Property(element, "Command")?.Value.Text is { } command && Sentence(NameWords(CommandName(element, command), stripTypes: false, stripCommand: true)) is { Length: > 0 } fromCommand)
            return fromCommand;
        if (Property(element, "Click")?.Value.Text is { } click && !IsMarkup(click) && Sentence(NameWords(click, stripTypes: true, stripCommand: true)) is { Length: > 0 } fromClick)
            return fromClick;
        return "";

        static string Cap(string value) => value.Length <= 80 ? value : value[..80].TrimEnd();
    }

    private static string CommandName(Element element, string value)
    {
        if (!IsMarkup(value)) return value.Contains('.') ? value[(value.LastIndexOf('.') + 1)..] : value;
        if (ParseExtension(value) is not { IsComplete: true } extension) return "";
        var path = (extension.Argument("Path") ?? extension.Positional ?? extension.Argument("Member"))?.Value.Trim() ?? "";
        return path.Contains('.') ? path[(path.LastIndexOf('.') + 1)..] : path;
    }

    /// <summary>"saveAsButton", "Save_As_Click" or "OnSaveAs" as words: save, as.</summary>
    private static List<string> NameWords(string identifier, bool stripTypes, bool stripCommand = false)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        for (int i = 0; i < identifier.Length; i++)
        {
            var c = identifier[i];
            if (!char.IsLetterOrDigit(c)) { Flush(); continue; }
            if (current.Length > 0 && char.IsUpper(c) && (char.IsLower(identifier[i - 1]) || i + 1 < identifier.Length && char.IsLower(identifier[i + 1]) && char.IsUpper(identifier[i - 1]))) Flush();
            current.Append(c);
        }
        Flush();
        if (stripCommand)
        {
            if (words.Count > 1 && words[0].Equals("on", StringComparison.OrdinalIgnoreCase)) words.RemoveAt(0);
            while (words.Count > 1 && words[^1].ToLowerInvariant() is "command" or "cmd" or "click" or "clicked" or "handler") words.RemoveAt(words.Count - 1);
        }
        if (stripTypes)
        {
            while (words.Count > 1 && TypeWords.Contains(words[^1].ToLowerInvariant())) words.RemoveAt(words.Count - 1);
            while (words.Count > 1 && TypeWords.Contains(words[0].ToLowerInvariant())) words.RemoveAt(0);
            if (words.Count == 1 && TypeWords.Contains(words[0].ToLowerInvariant())) words.Clear();
        }
        return words;

        void Flush() { if (current.Length > 0) { words.Add(current.ToString()); current.Clear(); } }
    }

    private static string Sentence(List<string> words) => words.Count == 0 ? ""
        : string.Join(' ', words.Select((word, i) => i == 0 ? char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant()
            : word.All(char.IsUpper) && word.Length > 1 ? word : word.ToLowerInvariant()));

    // ------------------------------------------------------------------ Labels

    private static IEnumerable<XamlCodeAction> LabelFixes(Document document, Element input, Func<string, IEnumerable<TextEdit>, XamlCodeAction> create)
    {
        if (Previous(input) is not { } before || document.Kind(before) is not ("TextBlock" or "Label") || LabelText(document, before) is not { } words) yield break;
        var names = Names(document);
        var kind = document.Kind(input)!;
        if (document.Kind(before) == "Label")
        {
            if (Property(before, "Target") is not null || PropertyElement(before, "Target") is not null) yield break;
            var (inputName, naming) = Named(document, input, Camel(words) + kind, names);
            if (inputName is null) yield break;
            yield return create($"Point the label \"{words}\" at this {Words(kind)}", [.. naming, new(before.NameStart + before.NameLength, 0, $" Target=\"{{Binding ElementName={inputName}}}\"")]);
        }
        else if (Prefixed(input, Presentation, "AutomationProperties.LabeledBy") is { } labeledBy)
        {
            var (labelName, naming) = Named(document, before, Camel(words) + "Label", names);
            if (labelName is null) yield break;
            yield return create($"Label it with \"{words}\" (the text before it)", [.. naming, new(input.NameStart + input.NameLength, 0, $" {labeledBy}=\"{{Binding ElementName={labelName}}}\"")]);
        }
    }

    private static Fix? TargetFix(Document document, Element label)
    {
        if (Next(label) is not { } target || document.Kind(target) is not { } kind || !(Inputs.Contains(kind) || Operable.Contains(kind) || NamedControls.Contains(kind))) return null;
        var words = LabelText(document, label) ?? kind;
        var (name, naming) = Named(document, target, Camel(words) + kind, Names(document));
        return name is null ? null : new($"Set Target to the {Words(kind)} after it", [.. naming, new(label.NameStart + label.NameLength, 0, $" Target=\"{{Binding ElementName={name}}}\"")]);
    }

    /// <summary>The text a label shows, without its access key marker; null when it is bound or empty.</summary>
    private static string? LabelText(Document document, Element label)
    {
        string? value = document.Kind(label) == "TextBlock" ? Property(label, "Text")?.Value.Text ?? InnerText(label, document.Text) : KeyText(document, label)?.Text;
        if (value is null || IsMarkup(value)) return null;
        value = value.Replace("__", "\u0001", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).Replace('\u0001', '_').Trim().TrimEnd(':').Trim();
        return value.Length is > 0 and <= 80 ? value : null;
    }

    /// <summary>The element's name, or a new unique one and the edit that gives it.</summary>
    private static (string? Name, TextEdit[] Edits) Named(Document document, Element element, string wanted, HashSet<string> names)
    {
        if (NameOf(element) is { } existing) return (existing, []);
        if (element.Attribute(Language, "Name") is not null || element.Attribute("Name") is not null) return (null, []);
        var prefix = PrefixFor(element, Language);
        var attribute = prefix is null ? NamespaceOf(element) == Presentation ? "Name" : null : (prefix.Length == 0 ? "" : prefix + ":") + "Name";
        if (attribute is null) return (null, []);
        var name = wanted.Length == 0 || !char.IsLetter(wanted[0]) ? "element" : char.ToLowerInvariant(wanted[0]) + wanted[1..];
        var unique = name;
        for (int i = 2; names.Contains(unique); i++) unique = name + i;
        names.Add(unique);
        return (unique, [new(element.NameStart + element.NameLength, 0, $" {attribute}=\"{unique}\"")]);
    }

    private static HashSet<string> Names(Document document) =>
        document.Elements.Select(NameOf).OfType<string>().ToHashSet(StringComparer.Ordinal);

    private static string Camel(string words)
    {
        var parts = NameWords(words, stripTypes: false);
        return string.Concat(parts.Select(part => char.ToUpperInvariant(part[0]) + part[1..].ToLowerInvariant()));
    }

    private static Element? Previous(Element element)
    {
        if (element.Parent is not { } parent) return null;
        var siblings = Content(parent).ToList();
        int at = siblings.IndexOf(element);
        return at > 0 ? siblings[at - 1] : null;
    }

    private static Element? Next(Element element)
    {
        if (element.Parent is not { } parent) return null;
        var siblings = Content(parent).ToList();
        int at = siblings.IndexOf(element);
        return at >= 0 && at + 1 < siblings.Count ? siblings[at + 1] : null;
    }

    // ------------------------------------------------------------------ Access keys

    private static Fix? FreeKeyFix(Document document, Element element)
    {
        if (KeyText(document, element) is not { Mapped: true } source || AccessKey(source.Text, out int index) is not { } key || KeyScope(document, element) is not { } scope) return null;
        var used = document.OfKind(KeyHolders).Where(other => !ReferenceEquals(other, element) && !InTemplate(other) && ReferenceEquals(KeyScope(document, other), scope))
            .Select(other => KeyText(document, other) is { } text ? AccessKey(text.Text, out _) : null).OfType<char>().ToHashSet();
        used.Add(key);
        for (int i = 0; i < source.Text.Length; i++)
        {
            if (i == index || i == index + 1 || !char.IsLetterOrDigit(source.Text[i]) || used.Contains(char.ToUpperInvariant(source.Text[i]))) continue;
            if (i > 0 && source.Text[i - 1] == '_') continue;
            var letter = char.ToUpperInvariant(source.Text[i]);
            return new($"Use Alt+{letter} instead", [new(source.Start + index, 1, ""), new(source.Start + i, 0, "_")]);
        }
        return null;
    }

    // ------------------------------------------------------------------ Mouse only

    private static Fix? ButtonFix(Document document, Element element)
    {
        if (PrefixFor(element, Presentation) is not { } prefix) return null;
        // Written as a property element, a layout value cannot follow to the Button as an attribute.
        if (PropertyElements(element).Any(child => Layout.Contains(child.LocalName) || Layout.Contains(child.LocalName[(child.LocalName.IndexOf('.') + 1)..])
            && child.LocalName.StartsWith(element.LocalName + ".", StringComparison.Ordinal))) return null;
        var text = document.Text;
        var moved = new List<string>();
        var edits = new List<TextEdit>();
        var opening = new StringBuilder("<").Append(prefix.Length == 0 ? "" : prefix + ":").Append("Button");
        string title;
        var handler = element.Attributes.FirstOrDefault(attribute => MouseEvents.Contains(attribute.Name) && !IsMarkup(attribute.Value.Text));
        if (handler is not null)
        {
            // Click passes RoutedEventArgs: a handler that takes MouseButtonEventArgs cannot be wired to it.
            if (!TakesRoutedEventArgs(document, handler.Value.Text.Trim())) return null;
            opening.Append(" Click=\"").Append(Escape(handler.Value.Text.Trim())).Append('"');
            edits.Add(Removal(text, handler));
            title = $"Put it in a Button that calls {handler.Value.Text.Trim()} on click";
        }
        else if (PropertyElement(element, "InputBindings") is { } bindings && bindings.Children.FirstOrDefault(child => child.LocalName == "MouseBinding") is { } mouse
            && Property(mouse, "Command") is { } command)
        {
            // Click is one left click with no modifier, and a Button is its own command target: anything else is a different action.
            if (!IsLeftClick(mouse) || mouse.Children.Count > 0
                || mouse.Attributes.Any(attribute => !attribute.Name.StartsWith("xmlns", StringComparison.Ordinal) && SplitName(attribute.Name).Local is not ("MouseAction" or "Gesture" or "Command" or "CommandParameter")))
                return null;
            moved.Add(command.Value.Text);
            opening.Append(" Command=\"").Append(Escape(command.Value.Text)).Append('"');
            if (Property(mouse, "CommandParameter") is { } parameter)
            {
                opening.Append(" CommandParameter=\"").Append(Escape(parameter.Value.Text)).Append('"');
                moved.Add(parameter.Value.Text);
            }
            edits.Add(Content(bindings).Count() == 1 && bindings.Children.Count == 1 ? Removal(text, bindings.Start, bindings.End) : Removal(text, mouse.Start, mouse.End));
            title = "Put it in a Button with the same command";
        }
        else return null;
        if (FlatButtonStyle(document, element) is { } style) opening.Append(" Style=\"{StaticResource ").Append(style).Append("}\"");
        // Where it sits in its panel moves to the button, which now sits there.
        foreach (var attribute in element.Attributes.Where(attribute => Layout.Contains(SplitName(attribute.Name).Local) && Property(element, SplitName(attribute.Name).Local) == attribute))
        {
            moved.Add(attribute.Value.Text);
            opening.Append(' ').Append(attribute.Name).Append("=\"").Append(text[attribute.ValueStart..attribute.ValueEnd]).Append('"');
            edits.Add(Removal(text, attribute));
        }
        if (!SameContext(element, moved)) return null;
        opening.Append('>');
        edits.Add(new(element.Start, 0, opening.ToString()));
        edits.Add(new(element.End, 0, "</" + (prefix.Length == 0 ? "" : prefix + ":") + "Button>"));
        return new(title, edits);
    }

    /// <summary>A MouseBinding for one left click without modifiers, which is what a Button's Click is.</summary>
    private static bool IsLeftClick(Element mouse) =>
        (Property(mouse, "MouseAction")?.Value.Text.Trim() ?? Property(mouse, "Gesture")?.Value.Text.Trim()) is { } action && action.Equals("LeftClick", StringComparison.OrdinalIgnoreCase)
        && (Property(mouse, "MouseAction") is null || Property(mouse, "Gesture") is null);

    /// <summary>
    /// Whether markup values moved from the element to the Button around it still mean the same there. A binding reads the element's
    /// DataContext and a resource reference starts at the element's resources, so neither may move past an element that sets its own; a
    /// relative source starts somewhere else once moved. Literals and x:Static are the same anywhere.
    /// </summary>
    private static bool SameContext(Element element, IEnumerable<string> values)
    {
        var markup = values.Where(IsMarkup).Select(value => value.Trim()).Where(value => !value.StartsWith("{x:Static ", StringComparison.Ordinal)).ToArray();
        if (markup.Length == 0) return true;
        if (markup.Any(value => value.Contains("RelativeSource", StringComparison.Ordinal))) return false;
        return Property(element, "DataContext") is null && PropertyElement(element, "DataContext") is null && PropertyElement(element, "Resources") is null;
    }

    /// <summary>Whether the code-behind handler's second parameter accepts RoutedEventArgs. Unknown handlers are not wired.</summary>
    private static bool TakesRoutedEventArgs(Document document, string handler)
    {
        if (document.Context.Compilation is not { } compilation || document.Elements[0].Attribute(Language, "Class")?.Value.Text.Trim() is not { Length: > 0 } className) return false;
        if (compilation.GetTypeByMetadataName(className) is not { } type) return false;
        var methods = type.GetMembers(handler).OfType<IMethodSymbol>().ToArray();
        return methods.Length > 0 && methods.All(method => method.Parameters.Length == 2 && method.Parameters[1].Type.ToDisplayString() is "System.Windows.RoutedEventArgs" or "System.EventArgs" or "object");
    }

    private static readonly string[] FlatWords = ["Flat", "Quiet", "Bare", "Plain", "Chromeless", "Transparent", "Link", "Ghost", "Borderless", "Icon"];

    /// <summary>A keyed Button style of the app that draws no chrome, when one is in scope of the element.</summary>
    private static string? FlatButtonStyle(Document document, Element element)
    {
        var candidates = new List<string>();
        void Collect(IEnumerable<Element> elements, Document owner)
        {
            foreach (var style in elements.Where(candidate => candidate.LocalName == "Style" && NamespaceOf(candidate) == Presentation))
                if (style.Attribute(Language, "Key")?.Value.Text.Trim() is { Length: > 0 } key && !IsMarkup(key) && StyleKind(owner, style) is "Button"
                    && FlatWords.Any(word => key.Contains(word, StringComparison.OrdinalIgnoreCase))) candidates.Add(key);
        }
        Collect(document.Elements, document);
        foreach (var resource in document.Context.Resources?.Documents ?? [])
            if (resource.Text is { } text && text.Length <= 1_000_000 && text.Contains("TargetType", StringComparison.Ordinal))
                Collect(ReadDictionaries.GetValue(text, value => Read(value, CancellationToken.None)), document);
        foreach (var key in candidates.Distinct(StringComparer.Ordinal))
        {
            if (document.Context.Graph is { } graph) { if (graph.Lookup(element, key).Value is not null) return key; }
            else if (document.Elements.Any(style => style.Attribute(Language, "Key")?.Value.Text == key && style.Parent is { } holder
                && holder.LocalName.EndsWith(".Resources", StringComparison.Ordinal) && IsAncestor(holder.Parent, element))) return key;
        }
        return null;
    }

    private static bool IsAncestor(Element? ancestor, Element element)
    {
        for (var current = element.Parent; current is not null; current = current.Parent) if (ReferenceEquals(current, ancestor)) return true;
        return false;
    }

    // ------------------------------------------------------------------ Writing markup

    /// <summary>The prefix an element can use for <paramref name="ns"/>: empty for the default namespace, null when none is declared.</summary>
    internal static string? PrefixFor(Element element, string ns)
    {
        if (element.LookupNamespace("") == ns) return "";
        for (var current = element; current is not null; current = current.Parent)
            foreach (var attribute in current.Attributes)
                if (attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal) && attribute.Value.Text == ns && element.LookupNamespace(attribute.Name[6..]) == ns)
                    return attribute.Name[6..];
        return null;
    }

    private static string? Prefixed(Element element, string ns, string name) => PrefixFor(element, ns) is { } prefix ? (prefix.Length == 0 ? "" : prefix + ":") + name : null;

    private static string Escape(string value) => value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal);
}
