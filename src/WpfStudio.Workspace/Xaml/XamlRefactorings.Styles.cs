using System.Text;
using System.Text.RegularExpressions;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.Xaml.XamlSyntax;
using Kinds = WpfStudio.Contracts.XamlRefactoringKinds;

namespace WpfStudio.Workspace.Xaml;

/// <summary>Counts the sibling elements a new style can also be applied to, the same way in the form and in the worker.</summary>
public static class XamlStyleSiblings
{
    /// <summary>
    /// A sibling matches when it has every chosen <c>Name=Value</c> and the same Style as the element (<paramref name="basedOn"/>, or none).
    /// Each sibling is listed as its attributes, written <c>Name=Value</c>.
    /// </summary>
    public static bool Matches(IReadOnlyList<string> sibling, IReadOnlyCollection<string> chosen, string? basedOn) =>
        chosen.Count > 0 && chosen.All(sibling.Contains) && sibling.FirstOrDefault(pair => pair.StartsWith("Style=", StringComparison.Ordinal)) == (basedOn is null ? null : "Style=" + basedOn);

    public static int Count(IReadOnlyList<IReadOnlyList<string>>? siblings, IReadOnlyCollection<string> chosen, string? basedOn) =>
        siblings?.Count(sibling => Matches(sibling, chosen, basedOn)) ?? 0;
}

/// <summary>Extract to style.</summary>
internal static partial class XamlRefactorings
{
    /// <summary>Where an element sits and how big it is: these differ from element to element, so a style starts without them.</summary>
    private static readonly HashSet<string> LayoutProperties = new(StringComparer.Ordinal)
    {
        "Margin", "Width", "Height", "MinWidth", "MinHeight", "MaxWidth", "MaxHeight", "HorizontalAlignment", "VerticalAlignment"
    };

    /// <summary>What an element shows or does: its own data, rarely shared.</summary>
    private static readonly HashSet<string> ElementData = new(StringComparer.Ordinal)
    {
        "Content", "Text", "Header", "Title", "ToolTip", "Command", "CommandParameter", "CommandTarget", "ItemsSource", "SelectedItem", "SelectedValue",
        "SelectedIndex", "Source", "IsChecked", "Value", "TabIndex", "IsDefault", "IsCancel", "Tag", "DataContext", "DisplayMemberPath", "SelectedValuePath",
        "GroupName", "NavigateUri", "Password", "Uid"
    };

    /// <summary>Events by their usual names, for when the project's types are not known. An event is never a setter.</summary>
    private static bool LooksLikeEvent(string name) =>
        name.StartsWith("Preview", StringComparison.Ordinal) || name.EndsWith("Changed", StringComparison.Ordinal) || name.EndsWith("Click", StringComparison.Ordinal)
        || name is "Loaded" or "Unloaded" or "Initialized" or "Checked" or "Unchecked" or "GotFocus" or "LostFocus" or "KeyDown" or "KeyUp" or "MouseDown"
            or "MouseUp" or "MouseEnter" or "MouseLeave" or "MouseMove" or "Opened" or "Closed" or "Expanded" or "Collapsed" or "Scroll" or "TextInput";

    private static bool CanStyle(Document document, Element element)
    {
        if (element == document.Root || element.Parent is not { } parent || IsPropertyElement(element) || IsIgnored(element)) return false;
        if (IsPresentation(parent, "ResourceDictionary") || parent.LocalName.EndsWith(".Resources", StringComparison.Ordinal)) return false;
        if (ExtensionElements.ContainsKey(element.LocalName) || element.LocalName is "Style" or "Setter" or "MultiBinding" or "ResourceDictionary") return false;
        // Where the project's types are known, only framework elements take a style.
        if (document.Input.Compilation is not null && document.TypeOf(element) is { } type
            && !DerivesFrom(type, "System.Windows.FrameworkElement") && !DerivesFrom(type, "System.Windows.FrameworkContentElement")) return false;
        return true;
    }

    [GeneratedRegex(@"\{\s*(?:[A-Za-z_][\w\-]*:)?StaticResource\s+(?:ResourceKey\s*=\s*)?(?<key>\{[^{}]*\}|[^,}\s]+)")]
    private static partial Regex StaticReference();

    /// <summary>The element nearest <paramref name="from"/>, going up, whose resources in this file declare <paramref name="key"/>; null when none does.</summary>
    private static Element? DeclaringElement(Document document, Element? from, string key)
    {
        for (var current = from; current is not null; current = current.Parent)
        {
            if (IsPropertyElement(current)) continue;
            var dictionary = current == document.Root && IsPresentation(current, "ResourceDictionary") ? current
                : ResourcesOf(current) is { } resources ? Dictionary(resources) : null;
            if (dictionary is not null && KeysOf(dictionary).Contains(key, StringComparer.Ordinal)) return current;
        }
        return null;
    }

    /// <summary>
    /// Whether a StaticResource in a style written to <paramref name="target"/> finds what <paramref name="holder"/>'s resources declare.
    /// The element's own resources see every dictionary above it; the root's only its own; another file none of this one's.
    /// </summary>
    private static bool Sees(ResourceTarget target, Document document, Element holder) =>
        target.Id == "element" || target.Id == "root" && holder == document.Root;

    /// <summary>Where the implicit style an element without a Style of its own takes is declared: a dictionary in this file, or another file.</summary>
    private sealed record ImplicitStyleSource(string Where, Element? Holder, XamlResourceFile? File);

    /// <summary>
    /// The nearest implicit style for the element's type that this file, App.xaml and the dictionaries merged into either declare, or null
    /// when none of them does. A theme's or a library's style is not known here.
    /// </summary>
    private static ImplicitStyleSource? ImplicitStyleOf(Document document, Element element)
    {
        var key = ImplicitKey(element.Name);
        if (DeclaringElement(document, element.Parent, key) is { } holder) return new(ResourcesLabel(document, holder), holder, null);
        // A dictionary merged into this file comes before the application's own.
        foreach (var file in (document.Input.Files ?? []).OrderBy(file => file.MergedAt is null ? 1 : 0))
        {
            if (Read(new XamlRefactoringInput(file.Path, file.Text, file.Version, 0), document.Token) is not { } other) continue;
            var dictionary = IsPresentation(other.Root, "ResourceDictionary") ? other.Root : ResourcesOf(other.Root) is { } resources ? Dictionary(resources) : null;
            if (KeysOf(dictionary).Contains(key, StringComparer.Ordinal)) return new(file.Label, null, file);
        }
        return null;
    }

    /// <summary>Whether a style written to <paramref name="target"/> can name <paramref name="source"/>'s style as its BasedOn.</summary>
    private static bool Sees(ResourceTarget target, Document document, ImplicitStyleSource source) =>
        source.Holder is { } holder ? Sees(target, document, holder)
        : target.SameFile || string.Equals(Path.GetFullPath(target.In.Path), Path.GetFullPath(source.File!.Path), StringComparison.OrdinalIgnoreCase)
            || target.Id == "app" && source.File!.MergedAt is null;

    private static string ResourcesLabel(Document document, Element holder) =>
        holder == document.Root ? "this file's resources" : $"the {holder.LocalName}'s resources";

    private static IReadOnlyList<XamlStyleSetterChoice> SetterChoices(Document document, Element element)
    {
        var choices = new List<XamlStyleSetterChoice>();
        foreach (var attribute in element.Attributes)
        {
            if (IsDirective(attribute) || attribute.Name is "Name" or "Style") continue;
            var member = IsAttached(attribute) ? null : document.Member(element, attribute.Name);
            if (member is { IsEvent: true } || member is null && !IsAttached(attribute) && document.Input.Compilation is null && LooksLikeEvent(attribute.Name)) continue;
            if (member is { CanWrite: false }) continue;
            var value = attribute.Value.Text.Trim();
            string? reason = IsAttached(attribute) ? "Where it sits in its parent"
                : LayoutProperties.Contains(attribute.Name) ? "Layout of this element"
                : value.StartsWith("{Binding", StringComparison.Ordinal) || value.StartsWith("{x:Reference", StringComparison.Ordinal) ? "Bound to this element's data"
                : ElementData.Contains(attribute.Name) ? "Specific to this element"
                : null;
            choices.Add(new XamlStyleSetterChoice(attribute.Name, Raw(document, attribute), reason is null, reason));
        }
        return choices;
    }

    private static IReadOnlyList<Element> StyleSiblings(Element element) =>
        element.Parent!.Children.Where(child => child != element && child.Name == element.Name && !IsIgnored(child)).ToArray();

    private static IReadOnlyList<string> Pairs(Document document, Element element) =>
        element.Attributes.Where(attribute => !IsDirective(attribute)).Select(attribute => attribute.Name + "=" + Raw(document, attribute)).ToArray();

    private static XamlRefactoringOffer? OfferExtractStyle(Document document)
    {
        if (document is not { Element: { } element, OnTag: true } || !CanStyle(document, element)) return null;
        var setters = SetterChoices(document, element);
        if (setters.Count == 0) return null;
        var targets = Targets(document, element);
        if (targets.Count == 0) return null;
        var described = targets.Select(target =>
        {
            var placement = PlaceEntry(target, "<Probe />", [element.NameStart]);
            return Describe(target, 0, FindsStatically(target, placement, element.NameStart) ? null : ForwardReason(target, element));
        }).ToArray();
        var defaultTarget = targets.FirstOrDefault(target => target.Id == "root") ?? targets[0];
        var basedOn = element.Attribute("Style") is { } style ? Raw(document, style) : null;
        return new(Kinds.ExtractStyle, $"Extract {element.LocalName} attributes to a style…", new XamlRefactoringForm(
            SuggestedKey: UniqueKey(element.LocalName + "Style", defaultTarget.Keys), Targets: described, Setters: setters, TargetType: element.Name,
            Siblings: StyleSiblings(element).Select(sibling => Pairs(document, sibling)).ToArray(), BasedOn: basedOn));
    }

    private static XamlRefactoringResult ApplyExtractStyle(Document document, XamlRefactoringChoices choices)
    {
        if (document is not { Element: { } element, OnTag: true } || !CanStyle(document, element)) throw NotHere();
        var available = SetterChoices(document, element);
        var chosenNames = (choices.Properties ?? []).ToHashSet(StringComparer.Ordinal);
        var setters = available.Where(setter => chosenNames.Contains(setter.Property)).ToArray();
        if (setters.Length == 0) throw new RefactoringException("Tick at least one attribute for the style.");
        if (chosenNames.Count != setters.Length) throw NotHere();
        var target = Chosen(Targets(document, element), choices.Target);
        bool isImplicit = string.IsNullOrWhiteSpace(choices.Key);
        var style = element.Attribute("Style");
        var basedOn = style is null ? null : Raw(document, style);
        if (isImplicit)
        {
            if (target.Id == "element") throw new RefactoringException($"An implicit style in the {element.LocalName}'s own resources applies to what is inside it, not to the {element.LocalName}. Choose another place or give the style a key.");
            if (style is not null) throw new RefactoringException($"This {element.LocalName} has its own Style, which would hide an implicit one. Give the new style a key.");
            if (target.Keys.Contains(ImplicitKey(element.Name), StringComparer.Ordinal)) throw new RefactoringException($"{target.Label} already has an implicit style for {element.Name}.");
        }
        else if (ValidateKey(choices.Key, target) is { } problem) throw new RefactoringException(problem);
        // Without a Style of its own the element takes the nearest implicit style; a keyed style would replace it and an implicit one
        // farther away would hide behind it, so the new style is based on it.
        var inherited = style is null ? ImplicitStyleOf(document, element) : null;
        if (inherited is not null && !Sees(target, document, inherited))
            throw new RefactoringException($"This {element.LocalName} takes the implicit {element.Name} style from {inherited.Where}, which {target.Label} cannot see, so a style there could not keep it. Choose a place nearer the {element.LocalName}.");
        // A relative path is resolved against the file the style is written in.
        if (InAnotherFolder(document, target) && setters.FirstOrDefault(setter => IsRelativePath(setter.Property, element.Attribute(setter.Property)?.Value.Text ?? "")) is { } relative)
            throw new RefactoringException($"{relative.Property}=\"{relative.Value}\" is a path relative to this file, and {target.Label} is in another folder, where it would point elsewhere. Choose a place in this file, or leave {relative.Property} out.");
        // A StaticResource moved into the style is looked up from where the style is, not from the element.
        foreach (var setter in setters)
            foreach (Match match in StaticReference().Matches(setter.Value))
                if (match.Groups["key"].Value.Trim() is var used && DeclaringElement(document, element, used) is { } holder && !Sees(target, document, holder))
                    throw new RefactoringException($"{setter.Property} uses the resource '{used}' from {ResourcesLabel(document, holder)}, which {target.Label} cannot see. Choose a place nearer the {element.LocalName}, or leave {setter.Property} out.");
        if (basedOn is not null && basedOn.Contains("DynamicResource", StringComparison.Ordinal))
            throw new RefactoringException("The element's style is a DynamicResource, and a style can only be based on a StaticResource. Make it static first.");

        var chosenPairs = setters.Select(setter => setter.Property + "=" + setter.Value).ToArray();
        var users = new List<Element> { element };
        if (choices.ApplyToSiblings)
            users.AddRange(StyleSiblings(element).Where(sibling => XamlStyleSiblings.Matches(Pairs(document, sibling), chosenPairs, basedOn)));

        var edits = new EditSet(document);
        var namespaces = new Namespaces(target);
        namespaces.Require(element, [Prefix(element.Name), .. PrefixesUsed(element, element.Attributes.Where(attribute => chosenNames.Contains(attribute.Name) || attribute.Name == "Style"))]);
        var x = namespaces.For(Language, "x");
        var wpf = namespaces.For(Presentation, "wpf") is { Length: > 0 } prefix ? prefix + ":" : "";
        var key = choices.Key?.Trim();
        var markup = new StringBuilder($"<{wpf}Style");
        if (!isImplicit) markup.Append($" {X(x)}Key=\"{key}\"");
        markup.Append($" TargetType=\"{element.Name}\"");
        if (basedOn is not null) markup.Append($" BasedOn=\"{basedOn.Replace("\"", "&quot;", StringComparison.Ordinal)}\"");
        else if (inherited is not null) markup.Append($" BasedOn=\"{{StaticResource {{{X(x)}Type {element.Name}}}}}\"");
        markup.Append('>');
        foreach (var setter in setters)
            markup.Append($"\n{target.In.Unit}<{wpf}Setter Property=\"{setter.Property}\" Value=\"{setter.Value.Replace("\"", "&quot;", StringComparison.Ordinal)}\" />");
        markup.Append($"\n</{wpf}Style>");

        var uses = users.Select(user => user.NameStart).ToArray();
        var placement = PlaceEntry(target, markup.ToString(), uses);
        edits.Add(target.In.Path, target.In.Text, target.In.Input.Version, placement);
        namespaces.AddTo(edits);
        int forced = 0;
        foreach (var user in users)
        {
            var removed = user.Attributes.Where(attribute => chosenNames.Contains(attribute.Name)).ToArray();
            bool dynamic = choices.Dynamic || !FindsStatically(target, placement, user.NameStart);
            if (dynamic && !choices.Dynamic) forced++;
            var reference = $"{{{(dynamic ? "DynamicResource" : "StaticResource")} {key}}}";
            var own = user.Attribute("Style");
            if (isImplicit) foreach (var attribute in removed) edits.Add(XamlInspections.Removal(document.Text, attribute));
            else if (own is not null)
            {
                edits.Add(new TextEdit(own.ValueStart, own.ValueEnd - own.ValueStart, reference));
                foreach (var attribute in removed) edits.Add(XamlInspections.Removal(document.Text, attribute));
            }
            else
            {
                // The Style attribute takes the place of the first attribute it replaces, keeping the tag's layout.
                var first = removed.OrderBy(attribute => attribute.NameStart).First();
                edits.Add(new TextEdit(first.NameStart, first.ValueEnd + 1 - first.NameStart, $"Style=\"{reference}\""));
                foreach (var attribute in removed.Where(attribute => attribute != first)) edits.Add(XamlInspections.Removal(document.Text, attribute));
            }
        }
        if (forced > 0) edits.Warnings.Add($"{forced} element{(forced == 1 ? " comes" : "s come")} before the style is declared, so {(forced == 1 ? "it uses" : "they use")} DynamicResource.");
        if (isImplicit && target.Id != "element")
            edits.Warnings.Add($"An implicit style applies to every {element.LocalName} in {(target.SameFile ? "this file" : target.Id == "app" ? "the application" : "the places that merge " + target.Label)}.");
        return edits.Result();
    }
}
