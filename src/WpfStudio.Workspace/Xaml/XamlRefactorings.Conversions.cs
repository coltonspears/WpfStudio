using System.Text;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.Xaml.XamlSyntax;
using Kinds = WpfStudio.Contracts.XamlRefactoringKinds;

namespace WpfStudio.Workspace.Xaml;

/// <summary>Attributes and property elements, and a binding's Mode, UpdateSourceTrigger and FallbackValue.</summary>
internal static partial class XamlRefactorings
{
    internal static readonly IReadOnlyList<string> BindingModes = ["Default", "OneWay", "TwoWay", "OneTime", "OneWayToSource"];
    internal static readonly IReadOnlyList<string> UpdateSourceTriggers = ["Default", "PropertyChanged", "LostFocus", "Explicit"];

    /// <summary>The markup extensions that are also object elements, and the property their unnamed argument sets.</summary>
    private static readonly Dictionary<string, string> ExtensionElements = new(StringComparer.Ordinal)
    {
        ["Binding"] = "Path", ["StaticResource"] = "ResourceKey", ["DynamicResource"] = "ResourceKey", ["Static"] = "Member"
    };

    // ------------------------------------------------------------------ Attribute to property element

    private static bool CanBePropertyElement(Document document, XamlSyntax.Attribute attribute, out Extension? extension)
    {
        extension = null;
        var owner = attribute.Owner;
        if (IsPropertyElement(owner) || IsIgnored(owner) || IsDirective(attribute) || attribute.Name == "Name" || attribute.Value.Text.Length == 0) return false;
        if (document.Member(owner, attribute.Name) is { IsEvent: true }) return false;
        var name = PropertyElementName(owner, attribute);
        if (owner.Children.Any(child => child.Name == name)) return false;
        if (!LooksLikeExtension(attribute.Value.Text)) return true;
        extension = ParseExtension(attribute.Value.Text);
        if (extension is not { IsComplete: true } || !ExtensionElements.TryGetValue(SplitName(extension.Name).Local, out var positional)) return false;
        var local = SplitName(extension.Name).Local;
        var uri = owner.LookupNamespace(Prefix(extension.Name));
        if (local == "Static" ? uri != Language : uri is not (null or Presentation)) return false;
        // Two unnamed arguments, or a name given twice, have no element spelling.
        return extension.Arguments.Count(argument => argument.Name is null) <= 1
            && extension.Arguments.Select(argument => argument.Name ?? positional).Distinct(StringComparer.Ordinal).Count() == extension.Arguments.Count;
    }

    private static string PropertyElementName(Element owner, XamlSyntax.Attribute attribute) => IsAttached(attribute) ? attribute.Name : owner.Name + "." + attribute.Name;

    private static XamlRefactoringOffer? OfferToPropertyElement(Document document) =>
        document.Attribute is { } attribute && CanBePropertyElement(document, attribute, out _)
            ? new(Kinds.ToPropertyElement, $"Convert {attribute.Name} to a property element") : null;

    private static XamlRefactoringResult ApplyToPropertyElement(Document document)
    {
        if (document.Attribute is not { } attribute || !CanBePropertyElement(document, attribute, out var extension)) throw NotHere();
        var name = PropertyElementName(attribute.Owner, attribute);
        string markup;
        if (extension is null)
        {
            // "{}" only stops an attribute from reading as a markup extension; element text never does, so it is not part of the value there.
            var raw = Raw(document, attribute);
            var lead = raw.Length - raw.TrimStart().Length;
            if (raw.AsSpan(lead).StartsWith("{}", StringComparison.Ordinal)) raw = raw.Remove(lead, 2);
            markup = $"<{name}>{raw}</{name}>";
        }
        else
        {
            var positional = ExtensionElements[SplitName(extension.Name).Local];
            var element = new StringBuilder("<").Append(extension.Name);
            foreach (var argument in extension.Arguments)
                element.Append(' ').Append(argument.Name ?? positional).Append("=\"").Append(EscapeAttribute(Unquote(argument.Value))).Append('"');
            element.Append(" />");
            markup = $"<{name}>\n{document.Unit}{element}\n</{name}>";
        }
        var edits = new EditSet(document);
        edits.Add(XamlInspections.Removal(document.Text, attribute));
        edits.Add(InsertFirstChild(document, attribute.Owner, markup));
        return edits.Result();
    }

    /// <summary>A markup extension argument's value without its quotes and escapes.</summary>
    private static string Unquote(string value)
    {
        value = value.Trim();
        if (value.Length >= 2 && value[0] is '\'' or '"' && value[^1] == value[0]) value = value[1..^1];
        if (value.StartsWith('{')) return value;
        var builder = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length) i++;
            builder.Append(value[i]);
        }
        return builder.ToString();
    }

    // ------------------------------------------------------------------ Property element to attribute

    /// <summary>The attribute a property element can become, or null when its content has no attribute spelling.</summary>
    private static (string Name, string Value)? AttributeFor(Document document, Element property)
    {
        if (!IsPropertyElement(property) || property.Parent is not { } owner || IsIgnored(property) || property.Attributes.Count > 0 || property.EndTagStart is not { } close) return null;
        var (prefix, local) = SplitName(property.Name);
        var parts = local.Split('.');
        if (parts.Length != 2 || parts[1] is "Resources" or "Triggers" or "Style" or "Template" or "RowDefinitions" or "ColumnDefinitions" or "MergedDictionaries") return null;
        var ownerName = (prefix.Length > 0 ? prefix + ":" : "") + parts[0];
        var name = ownerName == owner.Name ? parts[1] : property.Name;
        if (owner.Attribute(name) is not null) return null;
        string? value = null;
        if (property.Children.Count == 0)
        {
            var content = document.Text[property.StartTagEnd..close];
            if (content.Contains("<!--", StringComparison.Ordinal) || content.Contains("<![CDATA[", StringComparison.Ordinal)) return null;
            var trimmed = content.Trim();
            if (trimmed.Length == 0 || trimmed.Contains('\n')) return null;
            value = (trimmed.StartsWith('{') ? "{}" : "") + trimmed.Replace("\"", "&quot;", StringComparison.Ordinal);
        }
        else if (property.Children.Count == 1 && !property.HasSignificantText && property.Children[0] is { Children.Count: 0, HasSignificantText: false } child && IsBlankAround(document, property, child))
        {
            var childLocal = SplitName(child.Name).Local;
            var uri = child.Namespace;
            if (childLocal == "SolidColorBrush" && uri is null or Presentation && child.Attributes.Count == 1 && child.Attribute("Color") is { } color && !LooksLikeExtension(color.Value.Text))
                value = Raw(document, color).Replace("\"", "&quot;", StringComparison.Ordinal);
            else if (ExtensionElements.TryGetValue(childLocal, out var positional) && (childLocal == "Static" ? uri == Language : uri is null or Presentation)
                && child.Attributes.All(attribute => !IsDirective(attribute) && !attribute.Name.Contains(':') && !HasEntities(attribute)))
            {
                var arguments = child.Attributes.OrderBy(attribute => attribute.Name == positional ? 0 : 1)
                    .Select(attribute => attribute.Name == positional ? ExtensionValue(attribute.Value.Text) : attribute.Name + "=" + ExtensionValue(attribute.Value.Text));
                var joined = string.Join(", ", arguments);
                value = EscapeAttribute("{" + child.Name + (joined.Length > 0 ? " " + joined : "") + "}");
            }
        }
        return value is null ? null : (name, value);
    }

    private static bool IsBlankAround(Document document, Element property, Element child) =>
        IsBlank(document.Text[property.StartTagEnd..child.Start]) && IsBlank(document.Text[child.End..property.EndTagStart!.Value]);

    /// <summary>A value as a markup extension argument: nested extensions as they are, others quoted when they hold a separator.</summary>
    private static string ExtensionValue(string value)
    {
        if (value.StartsWith('{') && !value.StartsWith("{}", StringComparison.Ordinal)) return value;
        return value.IndexOfAny([',', '=', '{', '}', '\'', '"']) >= 0 || value.Any(char.IsWhiteSpace) || value.Length == 0
            ? "'" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal) + "'" : value;
    }

    private static XamlRefactoringOffer? OfferToAttribute(Document document) =>
        document is { Element: { } property, OnTag: true } && AttributeFor(document, property) is { } attribute
            ? new(Kinds.ToAttribute, $"Convert {property.LocalName} to the attribute {attribute.Name}") : null;

    private static XamlRefactoringResult ApplyToAttribute(Document document)
    {
        if (document is not { Element: { } property, OnTag: true } || AttributeFor(document, property) is not { } attribute) throw NotHere();
        var edits = new EditSet(document);
        edits.Add(AddAttribute(document, property.Parent!, $"{attribute.Name}=\"{attribute.Value}\""));
        edits.Add(XamlInspections.Removal(document.Text, property.Start, property.End));
        return edits.Result();
    }

    // ------------------------------------------------------------------ Binding options

    private static Extension? BindingAt(Document document)
    {
        if (document.Attribute is not { } attribute || IsDirective(attribute) || IsIgnored(attribute.Owner) || HasEntities(attribute)) return null;
        var extension = ParseExtension(attribute.Value.Text);
        return extension is { IsComplete: true } && IsExtension(attribute.Owner, extension, Presentation, "Binding") ? extension : null;
    }

    private static XamlRefactoringOffer? OfferBindingOptions(Document document)
    {
        if (BindingAt(document) is not { } binding) return null;
        string? Current(string name) => binding.Argument(name) is { } argument ? Unquote(argument.Value) : null;
        return new(Kinds.BindingOptions, "Set the binding's Mode, UpdateSourceTrigger or FallbackValue…",
            new XamlRefactoringForm(Mode: Current("Mode"), UpdateSourceTrigger: Current("UpdateSourceTrigger"), FallbackValue: Current("FallbackValue")));
    }

    private static XamlRefactoringResult ApplyBindingOptions(Document document, XamlRefactoringChoices choices)
    {
        if (BindingAt(document) is not { } binding) throw NotHere();
        var attribute = document.Attribute!;
        static string? Chosen(string? value) => string.IsNullOrWhiteSpace(value) || value == "Default" ? null : value.Trim();
        var mode = Chosen(choices.Mode);
        var trigger = Chosen(choices.UpdateSourceTrigger);
        var fallback = string.IsNullOrEmpty(choices.FallbackValue) ? null : choices.FallbackValue;
        if (mode is not null && !BindingModes.Contains(mode)) throw new RefactoringException($"'{mode}' is not a binding mode. Choose one from the list.");
        if (trigger is not null && !UpdateSourceTriggers.Contains(trigger)) throw new RefactoringException($"'{trigger}' is not an update trigger. Choose one from the list.");
        var quote = Quote(document, attribute);
        string Written(string value) => ExtensionValue(value).Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(quote.ToString(), quote == '"' ? "&quot;" : "&apos;", StringComparison.Ordinal);
        // The arguments are written again as one run: each kept one as the file has it, with a changed value in place, then
        // the added ones. Separators come from what remains, so removing and adding in one go never leaves a stray comma.
        var text = attribute.Value.Text;
        var arguments = binding.Arguments;
        int NameStart(int index) => arguments[index].Name is { } name ? Math.Max(0, text.LastIndexOf(name, arguments[index].Start, StringComparison.Ordinal)) : arguments[index].Start;
        int End(int index) => arguments[index].Start + arguments[index].Length;
        (string Name, string? Value)[] options = [("Mode", mode), ("UpdateSourceTrigger", trigger), ("FallbackValue", fallback)];
        var present = new HashSet<string>(StringComparer.Ordinal);
        var kept = new List<string>();
        for (int index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            var option = Array.FindIndex(options, option => option.Name == argument.Name);
            if (option < 0 || !present.Add(options[option].Name)) kept.Add(text[NameStart(index)..End(index)]);
            else if (options[option].Value is { } value) kept.Add(text[NameStart(index)..argument.Start] + Written(value));
        }
        kept.AddRange(options.Where(option => option.Value is not null && !present.Contains(option.Name)).Select(option => option.Name + "=" + Written(option.Value!)));
        var separator = arguments.Count > 1 ? text[End(0)..NameStart(1)] : ", ";
        int from, to;
        if (arguments.Count == 0) from = to = text.IndexOf('{') + 1 + binding.Name.Length;
        else { from = NameStart(0); to = End(arguments.Count - 1); }
        // With no arguments left, the space after the extension's name goes too; with none before, one is needed.
        if (kept.Count == 0) while (from > 0 && char.IsWhiteSpace(text[from - 1])) from--;
        var written = string.Join(separator, kept);
        if (arguments.Count == 0 && written.Length > 0) written = " " + written;
        var edits = new EditSet(document);
        edits.Add(new TextEdit(attribute.ValueStart + from, to - from, written));
        return edits.Result();
    }
}
