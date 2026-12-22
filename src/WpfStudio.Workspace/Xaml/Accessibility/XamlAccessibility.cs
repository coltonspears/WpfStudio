using System.Net;
using Microsoft.CodeAnalysis;
using WpfStudio.Core.Accessibility;
using static WpfStudio.Workspace.Xaml.XamlInspections;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// Finds what a screen reader or a keyboard user cannot use, in markup that is already read: controls without a name, inputs
/// without a label, access keys that go nowhere or twice, things only a mouse can click, hidden keyboard focus, text that is
/// too faint, and columns without a header. A checker that cries wolf is switched off, so every rule stays silent wherever
/// the markup does not settle the question: bindings, styles and templates may supply what is missing.
/// </summary>
internal static partial class XamlAccessibility
{
    /// <summary>The findings of every rule the settings leave on, with the severity the settings give them.</summary>
    public static IEnumerable<Finding> Inspect(IReadOnlyList<Element> elements, string text, XamlAccessibilityContext context, CancellationToken token)
    {
        if (!context.Settings.Enabled || elements.Count == 0) return [];
        try
        {
            var document = new Document(elements, text, context);
            return Findings(document, token).Select(found => found.Finding).OrderBy(finding => finding.Start).ToArray();
        }
        finally
        {
            Forget();
        }
    }

    private static readonly (string Rule, Func<Document, IEnumerable<(Element, Finding)>> Inspect)[] Rules =
    [
        (AccessibilityRules.MissingName, MissingNames),
        (AccessibilityRules.UnlabeledInput, UnlabeledInputs),
        (AccessibilityRules.AccessKeyWithoutTarget, AccessKeysWithoutTarget),
        (AccessibilityRules.UnnamedImage, UnnamedImages),
        (AccessibilityRules.DuplicateAccessKey, DuplicateAccessKeys),
        (AccessibilityRules.MouseOnly, MouseOnly),
        (AccessibilityRules.FocusRemoved, FocusRemoved),
        (AccessibilityRules.FocusVisualRemoved, FocusVisualRemoved),
        (AccessibilityRules.LowContrast, LowContrast),
        (AccessibilityRules.MissingColumnHeader, MissingColumnHeaders),
    ];

    // ------------------------------------------------------------------ The document as the rules see it

    /// <summary>One analysis of one document: its elements, what each one is, and which findings comments silence.</summary>
    internal sealed class Document
    {
        private readonly Dictionary<Element, string?> _kinds;
        private readonly Dictionary<string, List<Element>> _byKind = new(StringComparer.Ordinal);
        private readonly List<Element> _kinded = [];

        public Document(IReadOnlyList<Element> elements, string text, XamlAccessibilityContext context)
        {
            Elements = elements;
            Text = text;
            Context = context;
            Suppressions = Suppressions.Read(text, elements);
            _kinds = new(elements.Count);
            // Every element's kind once, so that each rule walks only the elements it is about.
            foreach (var element in elements)
            {
                var kind = KindOf(element);
                _kinds[element] = kind;
                if (kind is null) continue;
                _kinded.Add(element);
                if (!_byKind.TryGetValue(kind, out var list)) _byKind[kind] = list = [];
                list.Add(element);
            }
        }

        public IReadOnlyList<Element> Elements { get; }
        public string Text { get; }
        public XamlAccessibilityContext Context { get; }
        public Suppressions Suppressions { get; }

        /// <summary>
        /// The WPF type an element is, by its local name: a presentation element as written, and a custom element as the framework
        /// control it derives from when the project's compilation knows it. Null for property elements and unknown types.
        /// </summary>
        public string? Kind(Element element) => _kinds.TryGetValue(element, out var known) ? known : _kinds[element] = KindOf(element);

        private string? KindOf(Element element)
        {
            if (element.LocalName.Contains('.') || IsIgnored(element)) return null;
            var ns = NamespaceOf(element);
            if (ns == Presentation) return element.LocalName;
            if (ns is null || ns == Language || Context.Types?.Resolve(element, element.Name) is not { } type) return null;
            for (var current = type.BaseType; current is not null; current = current.BaseType)
                if (IsFramework(current) && Derivable.Contains(current.Name)) return current.Name;
            return null;
        }

        /// <summary>True for a custom element whose kind came from its base type: its own style may supply what the base lacks.</summary>
        public bool IsCustom(Element element) => Kind(element) is not null && NamespaceOf(element) != Presentation;

        /// <summary>The elements of these kinds, in document order.</summary>
        public IEnumerable<Element> OfKind(params string[] kinds) => kinds.Length == 1
            ? _byKind.GetValueOrDefault(kinds[0]) ?? []
            : _kinded.Where(element => kinds.Contains(_kinds[element]));
    }

    // ------------------------------------------------------------------ Namespaces, worked out once per element

    private const string Compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    /// <summary>What an element's namespace is and whether it is ignorable; the parser's own lookups walk to the root every time.</summary>
    private sealed class Facts(string? ns, bool ignored, string[] ignorable)
    {
        public string? Namespace { get; } = ns;
        public bool Ignored { get; } = ignored;
        /// <summary>The namespaces mc:Ignorable makes ignorable here and below.</summary>
        public string[] Ignorable { get; } = ignorable;
    }

    /// <summary>
    /// What has been worked out about the elements of one parsed document during one analysis. The few documents an analysis
    /// looks at (the file, and theme dictionaries for contrast) are kept per thread, so nothing is shared or locked, and are
    /// forgotten when the analysis ends.
    /// </summary>
    private sealed class Tree(Element root)
    {
        public Element Root { get; } = root;
        /// <summary>Whether anything in the document can be ignorable: most documents have no design-time markup at all.</summary>
        public readonly bool AnyIgnorable = Mentions(root);
        public readonly Dictionary<Element, Facts> Facts = [];
        public readonly Dictionary<Element, Element[]> PropertyChildren = [];
        public readonly Dictionary<Element, bool> Covering = [];
    }

    [ThreadStatic]
    private static List<Tree>? t_trees;

    private static Tree TreeOf(Element element)
    {
        var root = element;
        while (root.Parent is { } parent) root = parent;
        var trees = t_trees ??= [];
        for (int index = trees.Count - 1; index >= 0; index--)
            if (ReferenceEquals(trees[index].Root, root)) return trees[index];
        if (trees.Count == 8) trees.RemoveAt(0);
        var tree = new Tree(root);
        trees.Add(tree);
        return tree;
    }

    /// <summary>Lets go of what this thread worked out, so that no parsed document outlives its analysis.</summary>
    private static void Forget() => t_trees?.Clear();

    private static bool Mentions(Element root)
    {
        var pending = new Stack<Element>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            foreach (var attribute in element.Attributes)
                if (attribute.Value.Text is Design or Compatibility || attribute.Name.EndsWith(":Ignorable", StringComparison.Ordinal)) return true;
            foreach (var child in element.Children) pending.Push(child);
        }
        return false;
    }

    private static Facts FactsOf(Element element) => FactsOf(TreeOf(element), element);

    private static Facts FactsOf(Tree tree, Element element)
    {
        if (tree.Facts.TryGetValue(element, out var known)) return known;
        var parent = element.Parent is { } owner ? FactsOf(tree, owner) : null;
        var ignorable = parent?.Ignorable ?? [];
        if (element.Attribute(Compatibility, "Ignorable") is { } declared)
            ignorable = [.. ignorable, .. declared.Value.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(element.LookupNamespace).OfType<string>()];
        var ns = element.Namespace;
        bool ignored = parent?.Ignored == true || ns is Design or Compatibility || ns is not null && ignorable.Contains(ns);
        return tree.Facts[element] = new(ns, ignored, ignorable);
    }

    /// <summary>The element's namespace URI.</summary>
    internal static string? NamespaceOf(Element element) => TreeOf(element).AnyIgnorable ? FactsOf(element).Namespace : element.Namespace;

    /// <summary>In a design-time or mc:Ignorable namespace, or inside such an element: not part of the running UI.</summary>
    internal static bool IsIgnored(Element element) => TreeOf(element).AnyIgnorable && FactsOf(element).Ignored;

    private static bool IsFramework(INamedTypeSymbol type) => type.ContainingNamespace?.ToDisplayString() is { } ns && ns.StartsWith("System.Windows", StringComparison.Ordinal)
        && type.ContainingAssembly?.Name is "PresentationFramework" or "PresentationCore";

    /// <summary>The framework types a custom control is judged as when it derives from one.</summary>
    private static readonly HashSet<string> Derivable = new(StringComparer.Ordinal)
    {
        "Button", "ToggleButton", "RepeatButton", "CheckBox", "RadioButton", "MenuItem", "TabItem", "Hyperlink", "TextBox", "PasswordBox", "ComboBox",
        "Slider", "DatePicker", "ListBox", "ListView", "ProgressBar", "Label", "Image", "DataGrid", "TreeView", "Expander", "RichTextBox",
        "GridViewColumn", "DataGridTextColumn", "DataGridCheckBoxColumn", "DataGridComboBoxColumn", "DataGridTemplateColumn", "DataGridHyperlinkColumn",
        "DataGridBoundColumn", "DataGridColumn",
    };

    // ------------------------------------------------------------------ Suppression comments

    /// <summary>
    /// <c>&lt;!-- a11y: ignore WSA003 --&gt;</c> just before an element silences that rule for the element, and without ids every rule.
    /// Before the root element, it silences the whole file.
    /// </summary>
    internal sealed class Suppressions(string text)
    {
        private readonly Dictionary<int, Scope> _byEnd = [];
        public Scope? File { get; private set; }

        internal sealed record Scope(bool All, IReadOnlySet<string> Ids)
        {
            public bool Covers(string id) => All || Ids.Contains(id);
        }

        public static Suppressions Read(string text, IReadOnlyList<Element> elements)
        {
            var result = new Suppressions(text);
            int root = elements.Count > 0 ? elements[0].Start : text.Length;
            for (int at = text.IndexOf("<!--", StringComparison.Ordinal); at >= 0; at = text.IndexOf("<!--", at + 4, StringComparison.Ordinal))
            {
                int end = text.IndexOf("-->", at + 4, StringComparison.Ordinal);
                if (end < 0) break;
                if (Parse(text.AsSpan(at + 4, end - at - 4)) is { } scope)
                {
                    result._byEnd[end + 3] = scope;
                    if (end + 3 <= root) result.File = result.File is { } file ? new(file.All || scope.All, file.Ids.Union(scope.Ids).ToHashSet(StringComparer.Ordinal)) : scope;
                }
                at = end;
            }
            return result;
        }

        public bool Silences(string id, Element element) => File?.Covers(id) == true || Before(element)?.Covers(id) == true;

        /// <summary>The suppression comment separated from the element by nothing but whitespace.</summary>
        public Scope? Before(Element element)
        {
            if (_byEnd.Count == 0) return null;
            int at = element.Start;
            while (at > 0 && char.IsWhiteSpace(text[at - 1])) at--;
            return _byEnd.GetValueOrDefault(at);
        }

        private static Scope? Parse(ReadOnlySpan<char> body)
        {
            body = body.Trim();
            if (!body.StartsWith("a11y:", StringComparison.OrdinalIgnoreCase)) return null;
            body = body[5..].TrimStart();
            if (!body.StartsWith("ignore", StringComparison.OrdinalIgnoreCase)) return null;
            body = body[6..];
            if (body.Length > 0 && !char.IsWhiteSpace(body[0]) && body[0] != ',') return null;
            var ids = body.ToString().Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Where(AccessibilityRules.IsAccessibilityDiagnostic).ToHashSet(StringComparer.Ordinal);
            return new(ids.Count == 0, ids);
        }
    }

    // ------------------------------------------------------------------ What the markup says about an element

    /// <summary>An attribute written without a prefix, or with one for the presentation namespace (attached properties).</summary>
    internal static XamlSyntax.Attribute? Property(Element element, string name)
    {
        foreach (var attribute in element.Attributes)
        {
            var (prefix, local) = SplitName(attribute.Name);
            if (local == name && (prefix.Length == 0 || element.LookupNamespace(prefix) == Presentation)) return attribute;
        }
        return null;
    }

    /// <summary>A property element of <paramref name="element"/> named <c>Owner.Name</c> for any owner, such as Button.Content.</summary>
    internal static Element? PropertyElement(Element element, string name)
    {
        foreach (var child in PropertyElements(element))
        {
            var local = child.LocalName;
            if (local.Length == local.IndexOf('.') + 1 + name.Length && local.EndsWith(name, StringComparison.Ordinal)) return child;
        }
        return null;
    }

    /// <summary>The property elements among an element's children, found once: a panel may have hundreds of other children.</summary>
    internal static Element[] PropertyElements(Element element)
    {
        if (element.Children.Count == 0) return [];
        var tree = TreeOf(element);
        if (!tree.PropertyChildren.TryGetValue(element, out var found))
            tree.PropertyChildren[element] = found = [.. element.Children.Where(child => child.LocalName.Contains('.'))];
        return found;
    }

    /// <summary>The x:Name or Name of an element, when written as a literal.</summary>
    internal static string? NameOf(Element element)
    {
        var value = (LanguageAttribute(element, "Name") ?? element.Attribute("Name"))?.Value.Text.Trim();
        return string.IsNullOrEmpty(value) || value.StartsWith('{') ? null : value;
    }

    internal static bool IsFalse(XamlSyntax.Attribute? attribute) => attribute is not null && attribute.Value.Text.Trim().Equals("False", StringComparison.OrdinalIgnoreCase);
    internal static bool IsTrue(XamlSyntax.Attribute? attribute) => attribute is not null && attribute.Value.Text.Trim().Equals("True", StringComparison.OrdinalIgnoreCase);
    internal static bool IsMarkup(string value) => value.TrimStart().StartsWith('{') && !value.TrimStart().StartsWith("{}", StringComparison.Ordinal);

    /// <summary>
    /// Whether an element has a name of its own: AutomationProperties.Name with something in it, or a LabeledBy. An empty name is
    /// not a name. A property element counts whatever it holds, since it can hold a binding or a resource.
    /// </summary>
    internal static bool HasAutomationName(Element element)
    {
        if (Property(element, "AutomationProperties.Name") is { } name && name.Value.Text.Trim().Length > 0) return true;
        if (Property(element, "AutomationProperties.LabeledBy") is not null) return true;
        return PropertyElements(element).Any(child => child.LocalName is "AutomationProperties.Name" or "AutomationProperties.LabeledBy");
    }

    /// <summary>Taken out of the automation tree, or declared not to be seen: it needs no name.</summary>
    internal static bool IsHidden(Element element) =>
        Property(element, "AutomationProperties.AccessibilityView")?.Value.Text.Trim() is "Raw" || IsFalse(Property(element, "IsHitTestVisible"));

    /// <summary>
    /// Decoration: part of what a named control is read as, or below something hidden from automation. A screen reader reads the
    /// named control, not its parts.
    /// </summary>
    internal static bool IsDecorative(Element element) => IsHidden(element) || element.Parent is { } parent && Covers(parent);

    /// <summary>Controls read as one item: their whole content is what their name stands for.</summary>
    private static readonly string[] ReadAsOne = ["Button", "ToggleButton", "RepeatButton", "CheckBox", "RadioButton", "Hyperlink", "ListBoxItem", "ComboBoxItem", "ListViewItem"];
    /// <summary>Controls whose name stands for their header only: their content or submenu is read on its own.</summary>
    private static readonly string[] HeaderedControls = ["MenuItem", "TabItem", "Expander", "GroupBox", "TreeViewItem", "HeaderedContentControl", "HeaderedItemsControl"];

    /// <summary>
    /// Whether what is inside this element is read as part of a named control, or is below something hidden. A name on a window, a
    /// panel or a page does not: what is inside them is still read one by one.
    /// </summary>
    private static bool Covers(Element element)
    {
        return Covers(TreeOf(element), element);

        static bool Covers(Tree tree, Element element)
        {
            if (tree.Covering.TryGetValue(element, out var known)) return known;
            var dot = element.LocalName.IndexOf('.');
            bool covered = dot < 0
                ? IsHidden(element) || ReadAsOne.Contains(element.LocalName) && HasAutomationName(element)
                : element.Parent is { } owner && HeaderedControls.Contains(owner.LocalName) && element.LocalName[(dot + 1)..] is "Header" or "Icon" && HasAutomationName(owner);
            return tree.Covering[element] = covered || element.Parent is { } parent && Covers(tree, parent);
        }
    }

    private static readonly string[] TemplateKinds = ["ControlTemplate", "DataTemplate", "HierarchicalDataTemplate", "ItemsPanelTemplate"];

    /// <summary>Inside a ControlTemplate, where content and names come from the templated control.</summary>
    internal static bool InControlTemplate(Element element)
    {
        for (var parent = element.Parent; parent is not null; parent = parent.Parent)
            if (parent.LocalName == "ControlTemplate" || parent.LocalName.EndsWith(".Template", StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Inside any template: the markup is stamped out once per item or control.</summary>
    internal static bool InTemplate(Element element)
    {
        for (var parent = element.Parent; parent is not null; parent = parent.Parent)
            if (TemplateKinds.Contains(parent.LocalName) || parent.LocalName.EndsWith("Template", StringComparison.Ordinal) && parent.LocalName.Contains('.')) return true;
        return false;
    }

    /// <summary>A keyed resource is not on screen where it is written.</summary>
    internal static bool IsResource(Element element) => LanguageAttribute(element, "Key") is not null
        || element.Parent is { } parent && (parent.LocalName.EndsWith(".Resources", StringComparison.Ordinal) || parent.LocalName == "ResourceDictionary");

    /// <summary>An x: attribute such as x:Key, without resolving the prefix of every other attribute on the way.</summary>
    internal static XamlSyntax.Attribute? LanguageAttribute(Element element, string local)
    {
        foreach (var attribute in element.Attributes)
        {
            var name = attribute.Name;
            int colon = name.IndexOf(':');
            if (colon > 0 && name.Length - colon - 1 == local.Length && name.EndsWith(local, StringComparison.Ordinal)
                && !name.StartsWith("xmlns:", StringComparison.Ordinal) && element.LookupNamespace(name[..colon]) == Language) return attribute;
        }
        return null;
    }

    /// <summary>The children that are content: not property elements, and not in an ignorable namespace.</summary>
    internal static IEnumerable<Element> Content(Element element) => element.Children.Where(child => !child.LocalName.Contains('.') && !IsIgnored(child));

    /// <summary>The text written directly inside an element, decoded; null when it has child elements too or none at all.</summary>
    internal static string? InnerText(Element element, string text)
    {
        if (!element.HasSignificantText || element.EndTagStart is not { } end || element.StartTagEnd > end) return null;
        var raw = text[element.StartTagEnd..end];
        if (raw.Contains('<'))
        {
            // Text beside elements or in a CDATA section: only plain text is read.
            if (!raw.Contains("<![CDATA[", StringComparison.Ordinal) || element.Children.Count > 0) return null;
            raw = raw.Replace("<![CDATA[", "", StringComparison.Ordinal).Replace("]]>", "", StringComparison.Ordinal);
            return raw.Trim();
        }
        return WebUtility.HtmlDecode(raw).Trim();
    }

    /// <summary>The letter after the first single underscore, upper-cased; a doubled underscore is a literal one.</summary>
    internal static char? AccessKey(string value, out int index)
    {
        for (int i = 0; i + 1 < value.Length; i++)
        {
            if (value[i] != '_') continue;
            if (value[i + 1] == '_')
            {
                i++;
                continue;
            }
            if (char.IsLetterOrDigit(value[i + 1]))
            {
                index = i;
                return char.ToUpperInvariant(value[i + 1]);
            }
            break;
        }
        index = -1;
        return null;
    }

    /// <summary>"ToggleButton" as people say it: "toggle button".</summary>
    internal static string Words(string kind) => kind switch
    {
        "CheckBox" => "check box", "ListBox" => "list box", "ComboBox" => "combo box", "TextBox" => "text box", "PasswordBox" => "password box",
        "RichTextBox" => "rich text box", "DataGrid" => "data grid", "TreeView" => "tree view", "ListView" => "list view",
        _ => string.Concat(kind.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString())),
    };

    internal static Finding At(string id, string message, Element element, string severity) => new(id, message, element.NameStart, element.NameLength, severity);

    internal static Finding At(string id, string message, XamlSyntax.Attribute attribute, string severity) =>
        new(id, message, attribute.NameStart, Math.Max(attribute.NameLength, attribute.ValueEnd + 1 - attribute.NameStart), severity);
}
