using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.Xaml.XamlSyntax;
using Kinds = WpfStudio.Contracts.XamlRefactoringKinds;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// A dictionary in another file that a resource or style can be written to: App.xaml, or a dictionary merged into it or into this
/// file. <paramref name="MergedAt"/> is where this file merges it, null when the application does, which is loaded before any view.
/// <paramref name="SourceAt"/> is where the merging file's <c>ResourceDictionary Source</c> element starts, in this file or in App.xaml.
/// </summary>
public sealed record XamlResourceFile(string Path, string Text, long Version, string Label, bool IsApplication, int? MergedAt = null, int? SourceAt = null);

/// <summary>The markup a refactoring reads: the document, the caret and selection, the other dictionaries, and the project's types when known.</summary>
internal sealed record XamlRefactoringInput(string Path, string Text, long Version, int Position, int SelectionStart = 0, int SelectionLength = 0,
    IReadOnlyList<XamlResourceFile>? Files = null, Compilation? Compilation = null);

/// <summary>
/// The mechanical XAML edits WPF work is full of: extract a value or element to a resource, attributes to a style, wrap and unwrap,
/// and conversions between equivalent spellings. Each reads the markup only, keeps the author's indentation and line breaks, and
/// returns edits for the change review; none is offered where the result would not mean the same.
/// </summary>
internal static partial class XamlRefactorings
{
    private const int MaximumText = 2_000_000;

    public static IReadOnlyList<XamlRefactoringOffer> Offers(XamlRefactoringInput input, CancellationToken token = default)
    {
        if (Read(input, token) is not { } document) return [];
        var offers = new List<XamlRefactoringOffer>();
        void Add(XamlRefactoringOffer? offer)
        {
            if (offer is not null) offers.Add(offer);
        }
        // What the caret is on comes first: the attribute, then its element.
        Add(OfferExtractResource(document));
        Add(OfferBindingOptions(document));
        Add(OfferToPropertyElement(document));
        Add(OfferToAttribute(document));
        Add(OfferExtractStyle(document));
        Add(OfferWrap(document));
        Add(OfferRemoveWrapper(document));
        Add(OfferStackPanelToGrid(document));
        Add(OfferGridToStackPanel(document));
        Add(OfferExpand(document));
        Add(OfferCollapse(document));
        if (TouchesPreservedSpace(document)) offers.RemoveAll(offer => ChangesSpace.Contains(offer.Kind));
        return offers;
    }

    /// <summary>The refactorings that write, move or remove whitespace between elements rather than only inside one tag.</summary>
    private static readonly HashSet<string> ChangesSpace = new(StringComparer.Ordinal)
    {
        Kinds.ExtractResource, Kinds.ExtractStyle, Kinds.ToPropertyElement, Kinds.ToAttribute, Kinds.Wrap, Kinds.RemoveWrapper,
        Kinds.StackPanelToGrid, Kinds.GridToStackPanel, Kinds.CollapseElement
    };

    /// <summary>
    /// Whether the caret's element or the selection lies in, or holds, an element with xml:space="preserve". There every space is
    /// content the application shows, so nothing that indents, wraps or removes markup is offered.
    /// </summary>
    private static bool TouchesPreservedSpace(Document document)
    {
        var input = document.Input;
        int start = Math.Min(document.Element?.Start ?? input.Position, input.SelectionLength > 0 ? input.SelectionStart : input.Position);
        int end = Math.Max(document.Element?.End ?? input.Position, input.SelectionStart + input.SelectionLength);
        return document.Elements.Any(element => element.Start < end && element.End > start
            && element.Attributes.Any(attribute => attribute.Name == "xml:space" && attribute.Value.Text.Trim() == "preserve"));
    }

    public static XamlRefactoringResult Apply(XamlRefactoringInput input, string kind, XamlRefactoringChoices? choices, CancellationToken token = default)
    {
        if (Read(input, token) is not { } document) return Failed("The XAML is not well formed or is too large. Fix it and try again.");
        choices ??= new();
        if (ChangesSpace.Contains(kind) && TouchesPreservedSpace(document))
            return Failed("This markup keeps its spaces (xml:space=\"preserve\"), and this refactoring would change them.");
        try
        {
            return kind switch
            {
                Kinds.ExtractResource => ApplyExtractResource(document, choices),
                Kinds.BindingOptions => ApplyBindingOptions(document, choices),
                Kinds.ToPropertyElement => ApplyToPropertyElement(document),
                Kinds.ToAttribute => ApplyToAttribute(document),
                Kinds.ExtractStyle => ApplyExtractStyle(document, choices),
                Kinds.Wrap => ApplyWrap(document, choices),
                Kinds.RemoveWrapper => ApplyRemoveWrapper(document),
                Kinds.StackPanelToGrid => ApplyStackPanelToGrid(document),
                Kinds.GridToStackPanel => ApplyGridToStackPanel(document),
                Kinds.ExpandElement => ApplyExpand(document),
                Kinds.CollapseElement => ApplyCollapse(document),
                _ => Failed("This refactoring is not known to the language worker.")
            };
        }
        catch (RefactoringException exception)
        {
            return Failed(exception.Message);
        }
    }

    /// <summary>A reason the chosen refactoring cannot be made, said to the user as it is.</summary>
    private sealed class RefactoringException(string message) : Exception(message);
    private static XamlRefactoringResult Failed(string message) => new(null, message);
    private static RefactoringException NotHere() => new("This refactoring no longer applies here. Press Ctrl+. again.");

    // ------------------------------------------------------------------ The document

    /// <summary>One request's view of the markup: its elements, the element and attribute at the caret, and how it is laid out.</summary>
    private sealed class Document
    {
        public required XamlRefactoringInput Input { get; init; }
        public required string Text { get; init; }
        public required IReadOnlyList<Element> Elements { get; init; }
        public required Element Root { get; init; }
        public required CancellationToken Token { get; init; }
        public Element? Element { get; init; }
        public XamlSyntax.Attribute? Attribute { get; init; }
        /// <summary>True when the caret is in the element's tag but not in one of its attribute values.</summary>
        public bool OnTag { get; init; }
        public string NewLine => field ??= XamlInspections.NewLine(Text);
        public string Unit => field ??= IndentUnit(Text);
        public SchemaTypeResolver? Types => Input.Compilation is null ? null : field ??= new SchemaTypeResolver(Input.Compilation, Token);
        public string Path => Input.Path;

        /// <summary>The element's own indentation, or null when it shares its line with markup before it.</summary>
        public string? Indent(Element element) => XamlInspections.IndentBefore(Text, element.Start);

        /// <summary>The indentation of the element's children: that of the first child on its own line, or one unit more than the element's.</summary>
        public string ChildIndent(Element element) =>
            element.Children.Select(Indent).FirstOrDefault(indent => indent is not null) ?? (Indent(element) ?? "") + Unit;

        public INamedTypeSymbol? TypeOf(Element element)
        {
            if (Types is not { } types) return null;
            try
            {
                return types.Resolve(element, element.Name);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        public SchemaMember? Member(Element element, string name) =>
            TypeOf(element) is { } type && !name.Contains('.') ? SchemaMembers.Find(type, name) : null;
    }

    private static Document? Read(XamlRefactoringInput input, CancellationToken token)
    {
        var text = input.Text;
        if (text.Length > MaximumText || !XamlInspections.IsWellFormed(text, token)) return null;
        var elements = XamlSyntax.Read(text, token);
        if (elements.FirstOrDefault(element => element.Parent is null) is not { } root) return null;
        int position = Math.Clamp(input.Position, 0, text.Length);
        // The caret in a line's indentation means the element that line starts with, as in the Grid actions.
        if (position < text.Length && XamlInspections.IndentBefore(text, position) is not null) while (position < text.Length && text[position] is ' ' or '\t') position++;
        var element = elements.LastOrDefault(candidate => position >= candidate.Start && position <= candidate.StartTagEnd)
            ?? elements.LastOrDefault(candidate => candidate.EndTagStart is { } close && position >= close && position <= candidate.End);
        var attribute = element is null || position > element.StartTagEnd ? null
            : element.Attributes.FirstOrDefault(candidate => position >= candidate.NameStart && position <= candidate.ValueEnd + 1);
        return new Document
        {
            Input = input, Text = text, Elements = elements, Root = root, Token = token, Element = element, Attribute = attribute,
            OnTag = element is not null && (attribute is null || position < attribute.ValueStart)
        };
    }

    // ------------------------------------------------------------------ Reading helpers

    private static bool IsPropertyElement(Element element) => element.LocalName.Contains('.');
    private static bool IsIgnored(Element element) => XamlSchemaService.IgnoredElement(element);
    private static bool IsPresentation(Element element, string local) => element.LocalName == local && element.Namespace is null or Presentation;
    private static string Prefix(string name) => SplitName(name).Prefix;
    private static string PrefixOf(Element element) => SplitName(element.Name).Prefix is { Length: > 0 } prefix ? prefix + ":" : "";

    /// <summary>The element's content children: neither property elements nor markup the design tools ignore.</summary>
    private static IReadOnlyList<Element> ContentChildren(Element element) =>
        element.Children.Where(child => !IsPropertyElement(child) && !IsIgnored(child)).ToArray();

    /// <summary>An attribute that only the XAML reader, the designer or the namespace map reads, never a property of the element.</summary>
    private static bool IsDirective(XamlSyntax.Attribute attribute)
    {
        if (attribute.Name == "xmlns" || attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal) || attribute.Name.StartsWith("xml:", StringComparison.Ordinal)) return true;
        if (XamlSchemaService.IgnoredAttribute(attribute)) return true;
        var prefix = Prefix(attribute.Name);
        if (prefix.Length == 0) return false;
        var uri = attribute.Owner.LookupNamespace(prefix);
        return uri is Language or Design or "http://schemas.openxmlformats.org/markup-compatibility/2006";
    }

    private static bool IsAttached(XamlSyntax.Attribute attribute) => SplitName(attribute.Name).Local.Contains('.');
    /// <summary>The value exactly as the file spells it, entities included.</summary>
    private static string Raw(Document document, XamlSyntax.Attribute attribute) => document.Text[attribute.ValueStart..attribute.ValueEnd];

    private static char Quote(Document document, XamlSyntax.Attribute attribute) =>
        attribute.ValueStart > 0 && document.Text[attribute.ValueStart - 1] == '\'' ? '\'' : '"';

    /// <summary>An attribute written as the file wrote it, with its own quotes.</summary>
    private static string Written(Document document, XamlSyntax.Attribute attribute)
    {
        var quote = Quote(document, attribute);
        return attribute.Name + "=" + quote + Raw(document, attribute) + quote;
    }

    private static bool LooksLikeExtension(string value) => value.TrimStart().StartsWith('{') && !value.TrimStart().StartsWith("{}", StringComparison.Ordinal);

    /// <summary>
    /// Text that WPF reads the same as element content as it does as an attribute: element content loses its leading and trailing
    /// spaces, and runs of spaces, tabs and line breaks become one space.
    /// </summary>
    private static bool SurvivesAsElementText(string text) =>
        text.Length > 0 && text[0] != ' ' && text[^1] != ' ' && !text.Contains("  ", StringComparison.Ordinal) && text.IndexOfAny(['\t', '\r', '\n']) < 0;

    /// <summary>
    /// A literal attribute value written as element text, or null when element text would show something else. The "{}" escape only
    /// stops an attribute from reading as a markup extension; element text never does, so it is dropped. Entities stay as written.
    /// </summary>
    private static string? AsElementText(Document document, XamlSyntax.Attribute attribute)
    {
        string value = attribute.Value.Text, raw = Raw(document, attribute);
        if (value.StartsWith("{}", StringComparison.Ordinal))
        {
            if (!raw.StartsWith("{}", StringComparison.Ordinal)) return null;
            value = value[2..];
            raw = raw[2..];
        }
        return SurvivesAsElementText(value) ? raw : null;
    }

    private static bool HasEntities(XamlSyntax.Attribute attribute) => attribute.Value.Text.Length != attribute.ValueEnd - attribute.ValueStart;

    /// <summary>Text for a double-quoted attribute value.</summary>
    internal static string EscapeAttribute(string value) => value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal);

    /// <summary>The indentation one level adds in this file: a tab where lines are indented with tabs, otherwise the smallest step of spaces.</summary>
    internal static string IndentUnit(string text)
    {
        int smallest = int.MaxValue;
        int lines = 0;
        for (int i = 0; i < text.Length && lines < 4000; i++)
        {
            if (i != 0 && text[i - 1] != '\n') continue;
            lines++;
            if (text[i] == '\t') return "\t";
            int spaces = 0;
            while (i + spaces < text.Length && text[i + spaces] == ' ') spaces++;
            if (spaces > 0 && i + spaces < text.Length && text[i + spaces] is not ('\r' or '\n')) smallest = Math.Min(smallest, spaces);
        }
        return smallest is > 0 and <= 8 ? new string(' ', smallest) : "    ";
    }

    /// <summary>Moves a block of markup to another indentation: every following line that starts with <paramref name="from"/> starts with <paramref name="to"/> instead.</summary>
    internal static string Reindent(string block, string from, string to)
    {
        if (from == to) return block;
        var builder = new StringBuilder(block.Length);
        int start = 0;
        while (start < block.Length)
        {
            int end = block.IndexOf('\n', start);
            int next = end < 0 ? block.Length : end + 1;
            var line = block.AsSpan(start, next - start);
            if (start == 0) builder.Append(line);
            else if (line.StartsWith(from, StringComparison.Ordinal)) builder.Append(to).Append(line[from.Length..]);
            else if (line.Trim().IsEmpty) builder.Append(line);
            else if (to.StartsWith(from, StringComparison.Ordinal)) builder.Append(to[from.Length..]).Append(line);
            else builder.Append(line);
            start = next;
        }
        return builder.ToString();
    }

    /// <summary>Applies edits given in the file's offsets to the piece of it from <paramref name="start"/> to <paramref name="end"/>.</summary>
    private static string ApplyWithin(string text, int start, int end, IEnumerable<TextEdit> edits)
    {
        var local = edits.Select(edit => edit with { Start = edit.Start - start }).ToArray();
        if (local.Any(edit => edit.Start < 0 || edit.Start + edit.Length > end - start)) throw new InvalidOperationException("An edit reaches outside the markup it changes.");
        return ApplyEdits(text[start..end], local);
    }

    /// <summary>Applies non-overlapping edits. At one offset a removal goes before an insertion, so the inserted text stays.</summary>
    internal static string ApplyEdits(string text, IReadOnlyList<TextEdit> edits)
    {
        var ordered = edits.OrderByDescending(edit => edit.Start).ThenByDescending(edit => edit.Length).ToArray();
        int limit = int.MaxValue;
        var builder = new StringBuilder(text);
        foreach (var edit in ordered)
        {
            if (edit.Start < 0 || edit.Start + edit.Length > text.Length || edit.Start + edit.Length > limit) throw new InvalidOperationException("The refactoring's edits overlap.");
            builder.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.NewText);
            limit = edit.Start;
        }
        return builder.ToString();
    }

    /// <summary>The edit that inserts an attribute at the end of a start tag, on its own line where the tag's attributes are one to a line.</summary>
    private static TextEdit AddAttribute(Document document, Element element, string attribute)
    {
        var last = element.Attributes.LastOrDefault();
        if (last is null) return new(element.NameStart + element.NameLength, 0, " " + attribute);
        int before = last.NameStart;
        while (before > 0 && char.IsWhiteSpace(document.Text[before - 1])) before--;
        var leading = document.Text[before..last.NameStart];
        return new(Math.Min(document.Text.Length, last.ValueEnd + 1), 0, (leading.Contains('\n') ? leading : " ") + attribute);
    }

    /// <summary>Where a start tag's <c>/&gt;</c> begins with the whitespace before it, for a self-closing element; otherwise null.</summary>
    private static int? SelfClosingStart(Document document, Element element)
    {
        if (element.EndTagStart is not null || element.StartTagEnd < 2 || document.Text[(element.StartTagEnd - 2)..element.StartTagEnd] != "/>") return null;
        int start = element.StartTagEnd - 2;
        while (start > 0 && char.IsWhiteSpace(document.Text[start - 1]) && start - 1 > (element.Attributes.LastOrDefault()?.ValueEnd ?? element.NameStart + element.NameLength - 1)) start--;
        return start;
    }

    /// <summary>
    /// The edit that puts markup first among an element's children, on its own line where the element has its own line, opening a
    /// self-closing element to make room.
    /// </summary>
    private static TextEdit InsertFirstChild(Document document, Element element, string markup)
    {
        // Children written on the element's own line keep the new one there too.
        var indent = element.Children.Count > 0 && document.Indent(element.Children[0]) is null ? null : document.Indent(element);
        if (SelfClosingStart(document, element) is { } close)
        {
            if (indent is null) return new(close, element.StartTagEnd - close, ">" + Place(document, markup, "") + "</" + element.Name + ">");
            var childIndent = indent + document.Unit;
            return new(close, element.StartTagEnd - close, ">" + document.NewLine + childIndent + Place(document, markup, childIndent) + document.NewLine + indent + "</" + element.Name + ">");
        }
        if (indent is null) return new(element.StartTagEnd, 0, Place(document, markup, ""));
        var children = document.ChildIndent(element);
        if (element.EndTagStart is { } closing && string.IsNullOrWhiteSpace(document.Text[element.StartTagEnd..closing]))
            return new(element.StartTagEnd, closing - element.StartTagEnd, document.NewLine + children + Place(document, markup, children) + document.NewLine + indent);
        return new(element.StartTagEnd, 0, document.NewLine + children + Place(document, markup, children));
    }

    /// <summary>Markup written with \n line breaks and no indentation, placed at an indentation in this file.</summary>
    private static string Place(Document document, string markup, string indent) =>
        string.Join(document.NewLine, markup.Split('\n').Select((line, index) => index == 0 || line.Length == 0 ? line : indent + line));

    // ------------------------------------------------------------------ Edits

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>The edits of one refactoring, by file. Each file's edits become one edit covering what changed, so the review shows exactly that.</summary>
    private sealed class EditSet(Document document)
    {
        private readonly List<(string Path, string Text, long Version, List<TextEdit> Edits)> _files = [];
        public List<string> Warnings { get; } = [];

        public void Add(TextEdit edit) => Add(document.Path, document.Text, document.Input.Version, edit);

        public void Add(string path, string text, long version, TextEdit edit)
        {
            var file = _files.FirstOrDefault(item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase));
            if (file.Edits is null)
            {
                file = (path, text, version, []);
                _files.Add(file);
            }
            file.Edits.Add(edit);
        }

        public XamlRefactoringResult Result(SourceLocation? open = null)
        {
            var documents = new List<DocumentEdits>();
            foreach (var (path, text, version, edits) in _files)
            {
                var after = ApplyEdits(text, edits);
                if (after == text) continue;
                int prefix = 0;
                while (prefix < text.Length && prefix < after.Length && text[prefix] == after[prefix]) prefix++;
                int suffix = 0;
                while (suffix < text.Length - prefix && suffix < after.Length - prefix && text[^(suffix + 1)] == after[^(suffix + 1)]) suffix++;
                documents.Add(new DocumentEdits(path, version, [new TextEdit(prefix, text.Length - prefix - suffix, after[prefix..(after.Length - suffix)])], Hash(text)));
            }
            if (documents.Count == 0) return Failed("This refactoring would change nothing here.");
            return new(new WorkspaceEditResult(documents, Warnings.Distinct().ToArray()), null, open);
        }
    }
}
