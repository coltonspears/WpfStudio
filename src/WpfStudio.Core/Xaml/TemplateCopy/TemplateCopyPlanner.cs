using System.Text;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf;
using Element = WpfStudio.Core.Wpf.XamlPropertySourceDocument.Element;
using PartKind = WpfStudio.Core.Wpf.XamlPropertySourceDocument.PartKind;

namespace WpfStudio.Core.Xaml.TemplateCopy;

/// <summary>Where the copy goes: the element's own resources, the resources of the file's root, or another file's root (App.xaml or a dictionary).</summary>
public enum TemplateCopyDestinationKind { Element, Root, File }

/// <summary>A XAML file's text as the editor or the disk holds it; <paramref name="Version"/> is 0 for a file that is not open.</summary>
public sealed record TemplateCopyDocument(string Path, string Text, long Version);

/// <summary>
/// Everything a copy needs to become edits: the file and element it is for, the serialised template or style, the key (null for an
/// implicit style), and the destination; <paramref name="DestinationFile"/> is required for <see cref="TemplateCopyDestinationKind.File"/>.
/// </summary>
public sealed record TemplateCopyPlanRequest(TemplateCopyDocument Source, int ElementStart, TemplateCopyKind Kind, string TypeName, string WriterXaml,
    string? Key, TemplateCopyDestinationKind Destination, TemplateCopyDocument? DestinationFile = null);

/// <summary>The edits of one reviewed change, where the new resource starts afterwards, and notes for the review; or <paramref name="Error"/>.</summary>
public sealed record TemplateCopyPlan(IReadOnlyList<DocumentEdits> Edits, SourceLocation? Open, IReadOnlyList<string> Notes, string? Error = null);

/// <summary>
/// Turns a copied template or style into text edits: the resource goes into the destination dictionary (creating the
/// <c>&lt;X.Resources&gt;</c> element after any property elements already there, before the content), missing namespace
/// declarations go on the destination's root, and the element gets <c>Template</c> or <c>Style</c> pointing at the new key.
/// It changes no buffer: the shell reviews and applies the edits.
/// </summary>
public static class TemplateCopyPlanner
{
    private const char Marker = '\u0001'; // Never valid in XML text, so it cannot already be in a well-formed file.
    private static readonly XNamespace Language = TemplateCopyTarget.Language;

    /// <summary>
    /// An element cannot use its own resources through StaticResource: its attributes are read before its
    /// <c>&lt;X.Resources&gt;</c>. Resources on the element itself are therefore referenced dynamically.
    /// </summary>
    public static bool UsesDynamicReference(TemplateCopyElement element, TemplateCopyDestinationKind destination) =>
        destination == TemplateCopyDestinationKind.Element || destination == TemplateCopyDestinationKind.Root && element.IsRoot;

    /// <summary>The keys the destination dictionary already holds, an implicit style as <c>{x:Type Name}</c>; none when the text cannot be read.</summary>
    public static IReadOnlyList<string> Keys(string text, int elementStart, TemplateCopyDestinationKind destination)
    {
        try
        {
            var document = XamlPropertySourceDocument.Parse(text);
            var owner = destination == TemplateCopyDestinationKind.Element ? document.Elements.FirstOrDefault(element => element.Start == elementStart) : document.Elements[0];
            return owner is null || Dictionary(owner) is not { } dictionary ? [] : KeysOf(dictionary);
        }
        catch (XmlException)
        {
            return [];
        }
    }

    /// <summary>
    /// Whether <paramref name="dictionaryPath"/> is merged somewhere in <paramref name="texts"/> (App.xaml, the view): a
    /// <c>Source</c> that ends with its file name. Without it a StaticResource to the copy fails when the view loads.
    /// </summary>
    public static bool IsMerged(string dictionaryPath, IEnumerable<string> texts)
    {
        string name = Path.GetFileName(dictionaryPath);
        return texts.Any(text =>
        {
            for (int index = text.IndexOf("Source=", StringComparison.Ordinal); index >= 0; index = text.IndexOf("Source=", index + 7, StringComparison.Ordinal))
            {
                int open = index + 7;
                if (open >= text.Length || text[open] is not ('"' or '\'')) continue;
                int close = text.IndexOf(text[open], open + 1);
                if (close < 0) break;
                var value = text[(open + 1)..close].Replace('\\', '/');
                if (value.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase) || value.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        });
    }

    public static TemplateCopyPlan Plan(TemplateCopyPlanRequest request)
    {
        XamlPropertySourceDocument source, destination;
        try
        {
            source = XamlPropertySourceDocument.Parse(request.Source.Text);
        }
        catch (XmlException exception)
        {
            return Fail("This file is not well-formed XAML: " + exception.Message);
        }
        if (source.Elements.FirstOrDefault(element => element.Start == request.ElementStart) is not { } element
            || TemplateCopyTarget.Find(request.Source.Text, request.ElementStart) is not { } target || target.Start != element.Start)
            return Fail("The element is no longer where it was. Put the caret on it and try again.");
        var destinationFile = request.Destination == TemplateCopyDestinationKind.File && request.DestinationFile is { } file && !PathsEqual(file.Path, request.Source.Path)
            ? file : request.Source;
        if (request.Destination == TemplateCopyDestinationKind.File && request.DestinationFile is null) return Fail("Choose the file the copy goes to.");
        bool sameFile = ReferenceEquals(destinationFile, request.Source);
        var destinationKind = sameFile && request.Destination == TemplateCopyDestinationKind.File ? TemplateCopyDestinationKind.Root : request.Destination;
        if (destinationFile.Text.Contains(Marker, StringComparison.Ordinal)) return Fail("The destination file holds characters XAML does not allow.");
        try
        {
            destination = sameFile ? source : XamlPropertySourceDocument.Parse(destinationFile.Text);
        }
        catch (XmlException exception)
        {
            return Fail($"{Path.GetFileName(destinationFile.Path)} is not well-formed XAML: " + exception.Message);
        }
        var owner = destinationKind == TemplateCopyDestinationKind.Element ? element : destination.Elements[0];
        bool implicitStyle = request.Kind == TemplateCopyKind.Style && string.IsNullOrWhiteSpace(request.Key);
        if (implicitStyle && destinationKind == TemplateCopyDestinationKind.Element) return Fail("A style for every control of a type belongs in the file's or the application's resources.");
        string destinationLabel = destinationKind switch
        {
            TemplateCopyDestinationKind.Element => $"<{element.Name}>",
            TemplateCopyDestinationKind.Root => "This file",
            _ => Path.GetFileName(destinationFile.Path),
        };
        var dictionary = Dictionary(owner);
        if (TemplateCopyKeys.Problem(request.Key, implicitStyle, request.TypeName, dictionary is null ? [] : KeysOf(dictionary), destinationLabel) is { } problem)
            return Fail(problem);

        string text = destinationFile.Text;
        string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string unit = IndentUnit(text, destination);
        var destinationEdits = new List<TextEdit>();
        var notes = new List<string>();

        // The namespaces in scope where the resource goes, the nearest declaration winning, and every prefix the file uses.
        var container = dictionary ?? owner;
        var scope = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var attribute in container.Xml.AncestorsAndSelf().SelectMany(item => item.Attributes()).Where(attribute => attribute.IsNamespaceDeclaration))
            scope.TryAdd(attribute.Name.Namespace == XNamespace.None ? "" : attribute.Name.LocalName, attribute.Value);
        var used = destination.Elements[0].Xml.DescendantsAndSelf().SelectMany(item => item.Attributes())
            .Where(attribute => attribute.IsNamespaceDeclaration && attribute.Name.Namespace != XNamespace.None).Select(attribute => attribute.Name.LocalName).ToHashSet(StringComparer.Ordinal);
        TemplateCopyMarkup markup = new("", [], []);
        string Markup(string indent)
        {
            markup = TemplateCopyMarkupBuilder.Build(new(request.WriterXaml, request.Kind, request.TypeName, implicitStyle ? null : request.Key!.Trim(), scope, used, indent, unit, newLine));
            // The marker sits where the resource's tag starts, to find it once the edits are applied.
            return markup.Text.StartsWith(indent, StringComparison.Ordinal) ? indent + Marker + markup.Text[indent.Length..] : Marker + markup.Text;
        }

        if (dictionary is not null)
        {
            var entries = Objects(dictionary).ToArray();
            var holding = sameFile ? entries.FirstOrDefault(entry => entry.Start <= element.Start && element.Start < entry.End) : null;
            string outer = Indent(text, dictionary) ?? "";
            if (holding is not null)
            {
                // Defined before the entry that uses it, as a StaticResource needs.
                string indent = Indent(text, holding) ?? outer + unit;
                destinationEdits.Add(new(holding.Start, 0, Markup(indent)[indent.Length..] + newLine + indent));
            }
            else if (dictionary.Parts.LastOrDefault(part => part.Kind != PartKind.Text || !string.IsNullOrWhiteSpace(text[part.Start..part.End])) is { } last)
            {
                string indent = (entries.Length > 0 ? Indent(text, entries[^1]) : null) ?? outer + unit;
                destinationEdits.Add(new(last.ActualEnd, 0, newLine + Markup(indent)));
            }
            else destinationEdits.Add(EmptyContent(text, dictionary, newLine + Markup(outer + unit) + newLine + outer));
        }
        else
        {
            string outer = Indent(text, owner) ?? "", indent = outer + unit;
            string resources = owner.Name + ".Resources";
            string block = indent + "<" + resources + ">" + newLine + Markup(indent + unit) + newLine + indent + "</" + resources + ">";
            // After the property elements that lead the content (they set the element itself), before the content.
            Element? leadingProperty = null;
            foreach (var part in owner.Parts)
            {
                if (part.Kind == PartKind.Comment || part.Kind == PartKind.Text && string.IsNullOrWhiteSpace(text[part.Start..part.End])) continue;
                if (part.Child is { } child && child.Xml.Name.LocalName.Contains('.', StringComparison.Ordinal))
                {
                    leadingProperty = child;
                    continue;
                }
                break;
            }
            bool empty = owner.Parts.All(part => part.Kind == PartKind.Text && string.IsNullOrWhiteSpace(text[part.Start..part.End]));
            if (leadingProperty is not null) destinationEdits.Add(new(leadingProperty.End, 0, newLine + block));
            else if (empty) destinationEdits.Add(EmptyContent(text, owner, newLine + block + newLine + outer));
            else
            {
                var following = text.AsSpan(owner.StartTagEnd).TrimStart(" \t");
                bool contentOnNewLine = following.Length > 0 && following[0] is '\r' or '\n';
                destinationEdits.Add(new(owner.StartTagEnd, 0, newLine + block + (contentOnNewLine ? "" : newLine + indent)));
            }
        }
        if (markup.Error is { } markupError) return Fail(markupError);
        notes.AddRange(markup.Notes);

        // Declarations the copy needs that the destination lacks, on its root, in the start tag's own layout.
        if (markup.AddedNamespaces.Count > 0)
        {
            var root = destination.Elements[0];
            var declarations = new StringBuilder();
            foreach (var (prefix, uri) in markup.AddedNamespaces) declarations.Append(Separator(text, root)).Append("xmlns:").Append(prefix).Append("=\"").Append(uri).Append('"');
            destinationEdits.Add(new(root.Attributes.LastOrDefault()?.End ?? root.NameEnd, 0, declarations.ToString()));
        }

        // The element uses the copy, unless an implicit style applies by itself.
        var sourceEdits = sameFile ? destinationEdits : [];
        string property = request.Kind == TemplateCopyKind.Style ? "Style" : "Template";
        string? existing = request.Kind == TemplateCopyKind.Style ? target.Style : target.Template;
        bool propertyElement = request.Kind == TemplateCopyKind.Style ? target.HasStyleElement : target.HasTemplateElement;
        if (implicitStyle)
        {
            if (existing is not null || propertyElement)
                notes.Add($"This <{element.Name}> sets its own Style, so the new style for every {request.TypeName} does not apply to it.");
        }
        else
        {
            bool dynamic = UsesDynamicReference(target, destinationKind);
            // The extension is read in the element's default namespace; where that is not WPF's, it takes the element's own WPF prefix.
            string extensionPrefix = TemplateCopyTarget.IsPresentationNamespace(element.Xml.GetDefaultNamespace().NamespaceName) || target.Prefix.Length == 0 ? "" : target.Prefix + ":";
            string reference = "{" + extensionPrefix + (dynamic ? "DynamicResource " : "StaticResource ") + request.Key!.Trim() + "}";
            if (dynamic) notes.Add("An element cannot use its own resources through StaticResource, so the reference is a DynamicResource.");
            if (element.Attributes.FirstOrDefault(attribute => attribute.Name == property) is { } attribute)
            {
                sourceEdits.Add(new(attribute.ValueStart, attribute.ValueEnd - attribute.ValueStart, reference));
                notes.Add($"Replaces {property}=\"{attribute.Xml.Value}\" on the <{element.Name}>.");
            }
            else sourceEdits.Add(new(element.Attributes.LastOrDefault()?.End ?? element.NameEnd, 0, Separator(request.Source.Text, element) + property + "=\"" + reference + "\""));
            foreach (var child in element.Children.Where(child => IsPropertyElement(child, property)))
            {
                sourceEdits.Add(Removal(request.Source.Text, child));
                notes.Add($"Removes the <{child.Name}> element, which the copy replaces.");
            }
        }

        const string Overlap = "The edits for this element overlap. Simplify the element's markup and try again.";
        if (Merge(destinationEdits) is not { } mergedDestination) return Fail(Overlap);
        var after = WorkspaceEditTransaction.ApplyTextEdits(text, mergedDestination);
        int at = after.IndexOf(Marker, StringComparison.Ordinal);
        if (at < 0) return Fail("The copy could not be placed.");
        after = after.Remove(at, 1);
        mergedDestination = [.. mergedDestination.Select(edit => edit with { NewText = edit.NewText.Replace(Marker.ToString(), "", StringComparison.Ordinal) })];
        var (line, column) = XamlPropertySourceDocument.Position(after, at);
        int length = after.IndexOf('>', at) is var close and >= 0 ? close + 1 - at : 0;
        var open = new SourceLocation(destinationFile.Path, at, length, line, column, request.Kind == TemplateCopyKind.Style ? "Copied style" : "Copied template");

        var edits = new List<DocumentEdits> { new(destinationFile.Path, destinationFile.Version, mergedDestination, Hash(text)) };
        if (!sameFile && sourceEdits.Count > 0)
        {
            if (Merge(sourceEdits) is not { } mergedSource) return Fail(Overlap);
            edits.Insert(0, new(request.Source.Path, request.Source.Version, mergedSource, Hash(request.Source.Text)));
        }
        return new(edits, open, notes);
    }

    /// <summary>The dictionary element entries go into: the element itself when it is a ResourceDictionary, else its <c>&lt;X.Resources&gt;</c> or the single dictionary inside it; null when it has none.</summary>
    private static Element? Dictionary(Element owner)
    {
        if (IsResourceDictionary(owner)) return owner;
        if (owner.Children.FirstOrDefault(child => IsPropertyElement(child, "Resources")) is not { } resources) return null;
        var objects = Objects(resources).ToArray();
        return objects.Length == 1 && IsResourceDictionary(objects[0]) ? objects[0] : resources;
    }

    /// <summary>A property element <c>&lt;Type.Property&gt;</c>, whatever type it is written with.</summary>
    private static bool IsPropertyElement(Element element, string property)
    {
        var name = element.Xml.Name.LocalName;
        int dot = name.IndexOf('.', StringComparison.Ordinal);
        return dot > 0 && name[(dot + 1)..] == property;
    }

    private static bool IsResourceDictionary(Element element) => element.Xml.Name.LocalName == "ResourceDictionary" && TemplateCopyTarget.IsPresentationNamespace(element.Xml.Name.NamespaceName);

    /// <summary>The entries of a dictionary: its object children, without property elements such as MergedDictionaries.</summary>
    private static IEnumerable<Element> Objects(Element container) => container.Children.Where(child => !child.Xml.Name.LocalName.Contains('.', StringComparison.Ordinal));

    private static List<string> KeysOf(Element dictionary)
    {
        var keys = new List<string>();
        foreach (var entry in Objects(dictionary))
        {
            if (entry.Xml.Attribute(Language + "Key") is { } key) keys.Add(key.Value);
            else if (entry.Xml.Name.LocalName == "Style" && entry.Xml.Attribute("TargetType") is { } type)
                keys.Add(TemplateCopyKeys.Normalize(type.Value.TrimStart().StartsWith('{') ? type.Value : "{x:Type " + type.Value.Trim() + "}"));
        }
        return keys;
    }

    /// <summary>The whitespace before the element on its line, or null when other text comes first.</summary>
    private static string? Indent(string text, Element element)
    {
        int start = element.Start;
        while (start > 0 && text[start - 1] is ' ' or '\t') start--;
        return start == 0 || text[start - 1] is '\n' or '\r' ? text[start..element.Start] : null;
    }

    /// <summary>What goes before a new attribute: the line break and indent the author put between attributes, else one space.</summary>
    private static string Separator(string text, Element element) =>
        element.Attributes.LastOrDefault() is { } last && text[last.LeadingStart..last.Start] is var leading && leading.Contains('\n') ? leading : " ";

    /// <summary>The file's indentation step, from the first child indented under its parent; four spaces when nothing says.</summary>
    private static string IndentUnit(string text, XamlPropertySourceDocument document)
    {
        foreach (var element in document.Elements)
        {
            if (element.Parent is not { } parent || Indent(text, element) is not { } inner || Indent(text, parent) is not { } outer) continue;
            if (inner.Length > outer.Length && inner.StartsWith(outer, StringComparison.Ordinal)) return inner[outer.Length..];
        }
        return "    ";
    }

    /// <summary>Gives an element with no content the text <paramref name="content"/>, turning <c>&lt;X /&gt;</c> into <c>&lt;X&gt;…&lt;/X&gt;</c>.</summary>
    private static TextEdit EmptyContent(string text, Element element, string content)
    {
        if (element.End == element.StartTagEnd)
        {
            int from = element.Attributes.LastOrDefault()?.End ?? element.NameEnd;
            return new(from, element.End - from, ">" + content + "</" + element.Name + ">");
        }
        return new(element.StartTagEnd, element.CloseTagStart - element.StartTagEnd, content);
    }

    /// <summary>A property element removed with its line when nothing else is on it.</summary>
    private static TextEdit Removal(string text, Element child)
    {
        int start = child.Start;
        while (start > 0 && text[start - 1] is ' ' or '\t') start--;
        if (start > 0 && text[start - 1] == '\n')
        {
            start--;
            if (start > 0 && text[start - 1] == '\r') start--;
        }
        else start = child.Start;
        return new(start, child.End - start, "");
    }

    /// <summary>Joins an insertion with an edit that starts where it does, the insertion first; null when edits overlap.</summary>
    private static List<TextEdit>? Merge(List<TextEdit> edits)
    {
        var merged = new List<TextEdit>();
        foreach (var edit in edits.OrderBy(edit => edit.Start).ThenBy(edit => edit.Length))
        {
            if (merged.Count > 0 && merged[^1] is { Length: 0 } previous && previous.Start == edit.Start)
            {
                merged[^1] = new(edit.Start, edit.Length, previous.NewText + edit.NewText);
                continue;
            }
            if (merged.Count > 0 && merged[^1].Start + merged[^1].Length > edit.Start) return null;
            merged.Add(edit);
        }
        return merged;
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string Hash(string text) => DocumentStore.Hash(Encoding.UTF8.GetBytes(text));

    private static TemplateCopyPlan Fail(string error) => new([], null, [], error);
}
