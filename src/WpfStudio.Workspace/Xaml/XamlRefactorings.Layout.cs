using System.Globalization;
using System.Text.RegularExpressions;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.Xaml.XamlSyntax;
using Kinds = WpfStudio.Contracts.XamlRefactoringKinds;

namespace WpfStudio.Workspace.Xaml;

/// <summary>Wrapping and unwrapping, StackPanel and Grid, and open and self-closing elements.</summary>
internal static partial class XamlRefactorings
{
    /// <summary>The containers offered first. A typed name works too, such as a control of the project's own.</summary>
    internal static readonly IReadOnlyList<string> SingleChildContainers = ["Border", "Grid", "StackPanel", "DockPanel", "ScrollViewer", "Viewbox", "Expander", "GroupBox"];
    /// <summary>Only panels hold several elements.</summary>
    internal static readonly IReadOnlyList<string> PanelContainers = ["Grid", "StackPanel", "DockPanel", "WrapPanel"];

    /// <summary>What says where an element sits in its parent; it moves to a wrapper and back.</summary>
    private static readonly string[] AttachedLayout = ["Grid.Row", "Grid.Column", "Grid.RowSpan", "Grid.ColumnSpan", "DockPanel.Dock",
        "Canvas.Left", "Canvas.Top", "Canvas.Right", "Canvas.Bottom", "Panel.ZIndex"];

    /// <summary>What places a single element in its slot; the wrapper takes the slot, so it takes these too.</summary>
    private static readonly string[] Placement = ["Margin", "HorizontalAlignment", "VerticalAlignment"];

    [GeneratedRegex(@"^(?:[A-Za-z_][\w\-.]*:)?[A-Za-z_][\w]*$")]
    private static partial Regex ElementName();

    private static bool IsAttachedLayout(XamlSyntax.Attribute attribute) =>
        AttachedLayout.Contains(attribute.Name) && (attribute.Owner.LookupNamespace("") is null or Presentation);

    // ------------------------------------------------------------------ Wrap in…

    /// <summary>
    /// The elements to wrap: those the selection covers, when they are neighbours in one parent, otherwise the element at the caret.
    /// Null when that is the root, a property element, or something other than content of its parent.
    /// </summary>
    private static IReadOnlyList<Element>? WrapTargets(Document document)
    {
        IReadOnlyList<Element>? selected = null;
        if (document.Input.SelectionLength > 0)
        {
            int start = document.Input.SelectionStart, end = start + document.Input.SelectionLength;
            var covered = document.Elements.Where(element => element.Start >= start && element.End <= end).ToHashSet();
            var top = covered.Where(element => element.Parent is null || !covered.Contains(element.Parent)).OrderBy(element => element.Start).ToArray();
            if (top.Length > 0 && top.All(element => element.Parent is not null && element.Parent == top[0].Parent))
            {
                var siblings = top[0].Parent!.Children;
                int first = siblings.IndexOf(top[0]);
                bool adjacent = top.Select((element, index) => first + index < siblings.Count && siblings[first + index] == element).All(same => same);
                // Only whitespace and comments may stand between them.
                bool clean = adjacent && Enumerable.Range(0, top.Length - 1).All(index => IsBlank(document.Text[top[index].End..top[index + 1].Start]));
                if (clean) selected = top;
            }
        }
        selected ??= document.Element is { } element && document.OnTag ? [element] : null;
        if (selected is null || selected.Count == 0) return null;
        var parent = selected[0].Parent;
        if (parent is null || selected.Any(element => IsPropertyElement(element) || IsIgnored(element) || !element.IsClosed)) return null;
        if (IsPresentation(parent, "ResourceDictionary") || parent.LocalName.EndsWith(".Resources", StringComparison.Ordinal)) return null;
        // Under a property element only content can be wrapped; a brush in Background or a row definition cannot.
        if (IsPropertyElement(parent) && SplitName(parent.LocalName).Local.Split('.')[1] is not ("Content" or "Child" or "Children" or "Items" or "Header" or "ToolTip" or "Footer"))
            return null;
        // Where the project's types are known, only elements that draw can go into a panel or border.
        if (document.Input.Compilation is not null)
            foreach (var target in selected)
                if (document.TypeOf(target) is { } type && !DerivesFrom(type, "System.Windows.UIElement")) return null;
        return selected;
    }

    private static bool DerivesFrom(Microsoft.CodeAnalysis.INamedTypeSymbol type, string name)
    {
        for (var current = type; current is not null; current = current.BaseType)
            if (current.ToDisplayString() == name) return true;
        return false;
    }

    /// <summary>
    /// Whether an element holds nothing but its child elements and whitespace. An action that keeps only the children must not be
    /// offered where a comment sits beside them.
    /// </summary>
    private static bool NothingBesideChildren(Document document, Element element)
    {
        if (element.EndTagStart is not { } close) return true;
        int at = element.StartTagEnd;
        foreach (var child in element.Children)
        {
            if (!string.IsNullOrWhiteSpace(document.Text[at..child.Start])) return false;
            at = child.End;
        }
        return string.IsNullOrWhiteSpace(document.Text[at..close]);
    }

    private static bool IsBlank(string text)
    {
        var rest = text;
        while (rest.IndexOf("<!--", StringComparison.Ordinal) is var open and >= 0)
        {
            var close = rest.IndexOf("-->", open, StringComparison.Ordinal);
            if (close < 0) return false;
            rest = rest[..open] + rest[(close + 3)..];
        }
        return string.IsNullOrWhiteSpace(rest);
    }

    private static XamlRefactoringOffer? OfferWrap(Document document)
    {
        if (WrapTargets(document) is not { } targets) return null;
        var title = targets.Count == 1 ? $"Wrap {targets[0].LocalName} in…" : $"Wrap the {targets.Count} selected elements in…";
        return new(Kinds.Wrap, title, new XamlRefactoringForm(Choices: targets.Count == 1 ? SingleChildContainers : PanelContainers));
    }

    private static XamlRefactoringResult ApplyWrap(Document document, XamlRefactoringChoices choices)
    {
        if (WrapTargets(document) is not { } targets) throw NotHere();
        var container = (choices.Container ?? "").Trim();
        if (container.Length == 0) throw new RefactoringException("Choose or type the element to wrap in.");
        if (!ElementName().IsMatch(container)) throw new RefactoringException($"'{container}' is not an element name. Type a name such as Border or local:Card.");
        var prefix = Prefix(container);
        if (prefix.Length > 0 && targets[0].LookupNamespace(prefix) is null)
            throw new RefactoringException($"The prefix '{prefix}' is not declared in this file. Declare xmlns:{prefix} first.");
        var edits = new EditSet(document);
        bool single = targets.Count == 1;
        if (!single && !PanelContainers.Contains(container) && !container.Contains(':'))
            edits.Warnings.Add($"{container} may hold only one element; check that it can hold the {targets.Count} wrapped elements.");

        // Where the elements sit moves to the wrapper: the attached layout they all share, and for one element its margin and alignment.
        var moved = new List<XamlSyntax.Attribute>();
        foreach (var attribute in targets[0].Attributes)
        {
            bool layout = IsAttachedLayout(attribute), placement = single && Placement.Contains(attribute.Name);
            if (!layout && !placement) continue;
            if (targets.All(element => element.Attribute(attribute.Name) is { } same && Raw(document, same) == Raw(document, attribute))) moved.Add(attribute);
        }
        if (!single && targets.SelectMany(element => element.Attributes).Any(attribute => IsAttachedLayout(attribute) && !moved.Any(item => item.Name == attribute.Name)))
            edits.Warnings.Add($"The elements are placed differently in their {targets[0].Parent!.LocalName}; inside the {container} their own Grid, DockPanel or Canvas settings no longer apply.");
        var removals = targets.SelectMany(element => element.Attributes.Where(attribute => moved.Any(item => item.Name == attribute.Name)))
            .Select(attribute => XamlInspections.Removal(document.Text, attribute));
        int start = targets[0].Start, end = targets[^1].End;
        var body = ApplyWithin(document.Text, start, end, removals);
        var open = "<" + container + string.Concat(moved.Select(attribute => " " + Written(document, attribute))) + ">";
        var close = "</" + container + ">";
        var indent = document.Indent(targets[0]);
        var wrapped = indent is null
            ? open + body + close
            : open + document.NewLine + indent + document.Unit + Reindent(body, indent, indent + document.Unit) + document.NewLine + indent + close;
        edits.Add(new TextEdit(start, end - start, wrapped));
        return edits.Result();
    }

    // ------------------------------------------------------------------ Remove wrapper

    private static Element? WrapperChild(Document document)
    {
        if (document.Element is not { Parent: not null } wrapper || !document.OnTag || IsPropertyElement(wrapper) || IsIgnored(wrapper)) return null;
        if (!wrapper.IsClosed || wrapper.EndTagStart is null || wrapper.HasSignificantText || wrapper.Children.Count != 1) return null;
        // Its namespace declarations would go with it; its resources too. Its xml:lang sets the culture of the bindings inside, and
        // its xml:space how their text is read.
        if (wrapper.Attributes.Any(attribute => attribute.Name == "xmlns" || attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal)
            || attribute.Name.StartsWith("xml:", StringComparison.Ordinal))) return null;
        var child = wrapper.Children[0];
        if (IsPropertyElement(child) || IsIgnored(child) || !child.IsClosed || !NothingBesideChildren(document, wrapper)) return null;
        var parent = wrapper.Parent;
        if (IsPresentation(parent!, "ResourceDictionary") || parent!.LocalName.EndsWith(".Resources", StringComparison.Ordinal)) return null;
        return child;
    }

    private static XamlRefactoringOffer? OfferRemoveWrapper(Document document) =>
        WrapperChild(document) is { } child ? new(Kinds.RemoveWrapper, $"Remove the {document.Element!.LocalName} around {child.LocalName}") : null;

    private static XamlRefactoringResult ApplyRemoveWrapper(Document document)
    {
        if (WrapperChild(document) is not { } child) throw NotHere();
        var wrapper = document.Element!;
        var edits = new EditSet(document);
        var additions = new List<string>();
        var dropped = new List<string>();
        foreach (var attribute in wrapper.Attributes)
        {
            if (IsAttachedLayout(attribute) || Placement.Contains(attribute.Name))
            {
                if (child.Attribute(attribute.Name) is { } own)
                {
                    if (Raw(document, own) != Raw(document, attribute))
                        edits.Warnings.Add($"{child.LocalName} keeps its own {attribute.Name}; the {wrapper.LocalName}'s {attribute.Name}=\"{Raw(document, attribute)}\" is removed.");
                }
                else additions.Add(Written(document, attribute));
            }
            else if (!IsDirective(attribute) || attribute.Name.EndsWith(":Name", StringComparison.Ordinal)) dropped.Add(attribute.Name);
        }
        if (dropped.Count > 0) edits.Warnings.Add($"The {wrapper.LocalName}'s {string.Join(", ", dropped)} {(dropped.Count == 1 ? "is" : "are")} removed with it.");
        if (dropped.Any(name => name is "Name" || name.EndsWith(":Name", StringComparison.Ordinal)))
            edits.Warnings.Add($"Code that uses the {wrapper.LocalName}'s name will no longer compile.");
        var inner = additions.Count == 0 ? [] : new[] { AddAttribute(document, child, string.Join(" ", additions)) };
        var body = ApplyWithin(document.Text, child.Start, child.End, inner);
        var from = document.Indent(child);
        var to = document.Indent(wrapper);
        if (from is not null && to is not null) body = Reindent(body, from, to);
        edits.Add(new TextEdit(wrapper.Start, wrapper.End - wrapper.Start, body));
        return edits.Result();
    }

    // ------------------------------------------------------------------ Open and self-closing elements

    private static XamlRefactoringOffer? OfferExpand(Document document) =>
        document is { Element: { } element, OnTag: true } && SelfClosingStart(document, element) is not null
            ? new(Kinds.ExpandElement, $"Write <{element.Name}> with a closing tag") : null;

    private static XamlRefactoringResult ApplyExpand(Document document)
    {
        if (document is not { Element: { } element, OnTag: true } || SelfClosingStart(document, element) is not { } start) throw NotHere();
        var edits = new EditSet(document);
        edits.Add(new TextEdit(start, element.StartTagEnd - start, "></" + element.Name + ">"));
        return edits.Result();
    }

    private static bool CanCollapse(Document document, Element element) =>
        element is { IsClosed: true, EndTagStart: { } close, Children.Count: 0, HasSignificantText: false }
        && string.IsNullOrWhiteSpace(document.Text[element.StartTagEnd..close]);

    private static XamlRefactoringOffer? OfferCollapse(Document document) =>
        document is { Element: { } element, OnTag: true } && CanCollapse(document, element)
            ? new(Kinds.CollapseElement, $"Write <{element.Name}> as a self-closing element") : null;

    private static XamlRefactoringResult ApplyCollapse(Document document)
    {
        if (document is not { Element: { } element, OnTag: true } || !CanCollapse(document, element)) throw NotHere();
        var edits = new EditSet(document);
        int start = element.StartTagEnd - 1;
        edits.Add(new TextEdit(start, element.End - start, char.IsWhiteSpace(document.Text[start - 1]) ? "/>" : " />"));
        return edits.Result();
    }

    // ------------------------------------------------------------------ StackPanel and Grid

    private static bool StackPanelCanBeGrid(Document document, Element panel, out IReadOnlyList<Element> children)
    {
        children = ContentChildren(panel);
        if (!IsPresentation(panel, "StackPanel") || !panel.IsClosed || panel.EndTagStart is null || panel.HasSignificantText) return false;
        if (children.Count is 0 or > 64 || panel.Children.Any(child => IsPropertyElement(child) && child.LocalName != "StackPanel.Resources")) return false;
        if (panel.Attributes.Any(attribute => attribute.Name is "CanHorizontallyScroll" or "CanVerticallyScroll" or "ScrollOwner")) return false;
        var orientation = panel.Attribute("Orientation")?.Value.Text.Trim();
        return orientation is null or "Vertical" or "Horizontal";
    }

    private static XamlRefactoringOffer? OfferStackPanelToGrid(Document document) =>
        document is { Element: { } panel, OnTag: true } && StackPanelCanBeGrid(document, panel, out _) ? new(Kinds.StackPanelToGrid, "Convert StackPanel to Grid") : null;

    private static XamlRefactoringResult ApplyStackPanelToGrid(Document document)
    {
        if (document is not { Element: { } panel, OnTag: true } || !StackPanelCanBeGrid(document, panel, out var children)) throw NotHere();
        bool horizontal = panel.Attribute("Orientation")?.Value.Text.Trim() == "Horizontal";
        string prefix = PrefixOf(panel), axis = horizontal ? "Column" : "Row", size = horizontal ? "Width" : "Height";
        var edits = new EditSet(document);
        Rename(document, edits, panel, prefix + "Grid");
        if (panel.Attribute("Orientation") is { } orientation) edits.Add(XamlInspections.Removal(document.Text, orientation));
        foreach (var resources in panel.Children.Where(child => child.LocalName == "StackPanel.Resources")) Rename(document, edits, resources, prefix + "Grid.Resources");
        var definitions = $"<{prefix}Grid.{axis}Definitions>" + string.Concat(children.Select(_ => $"\n{document.Unit}<{prefix}{axis}Definition {size}=\"Auto\" />"))
            + $"\n</{prefix}Grid.{axis}Definitions>";
        edits.Add(InsertFirstChild(document, panel, definitions));
        for (int index = 0; index < children.Count; index++)
        {
            var value = index.ToString(CultureInfo.InvariantCulture);
            if (children[index].Attribute("Grid." + axis) is { } existing) edits.Add(new TextEdit(existing.ValueStart, existing.ValueEnd - existing.ValueStart, value));
            else edits.Add(new TextEdit(children[index].NameStart + children[index].NameLength, 0, $" Grid.{axis}=\"{value}\""));
        }
        return edits.Result();
    }

    /// <summary>Renames an element's start tag and, when it has one, its closing tag.</summary>
    private static void Rename(Document document, EditSet edits, Element element, string name)
    {
        edits.Add(new TextEdit(element.NameStart, element.NameLength, name));
        if (element.EndTagStart is { } close && document.Text.AsSpan(close + 2).StartsWith(element.Name, StringComparison.Ordinal))
            edits.Add(new TextEdit(close + 2, element.NameLength, name));
    }

    /// <summary>
    /// A Grid that is a stack already: one row (or column) per child, every one Auto, each child in its own in document order,
    /// nothing spanning and nothing laid out across the other axis.
    /// </summary>
    private static bool GridIsStack(Document document, Element grid, out bool horizontal, out IReadOnlyList<Element> children, out Element? holder, out XamlSyntax.Attribute? shorthand)
    {
        horizontal = false;
        children = ContentChildren(grid);
        holder = null;
        shorthand = null;
        if (!IsPresentation(grid, "Grid") || !grid.IsClosed || grid.EndTagStart is null || grid.HasSignificantText || children.Count == 0) return false;
        if (grid.Attributes.Any(attribute => attribute.Name is "ShowGridLines" or "IsSharedSizeScope")) return false;
        int? Count(string axis, string size, out Element? axisHolder, out XamlSyntax.Attribute? axisShorthand)
        {
            var holders = grid.Children.Where(child => child.LocalName == $"Grid.{axis}Definitions").ToArray();
            axisHolder = holders.FirstOrDefault();
            axisShorthand = grid.Attribute(axis + "Definitions");
            if (holders.Length > 1 || holders.Length == 1 && axisShorthand is not null) return null;
            if (axisShorthand is not null)
            {
                var sizes = axisShorthand.Value.Text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
                return sizes.All(item => item == "Auto") ? sizes.Length : null;
            }
            if (axisHolder is null) return 0;
            return axisHolder.Children.All(definition => definition.LocalName == axis + "Definition" && definition.Children.Count == 0 && !definition.HasSignificantText
                && definition.Attributes.Count == 1 && definition.Attribute(size)?.Value.Text.Trim() == "Auto") ? axisHolder.Children.Count : null;
        }
        if (Count("Row", "Height", out var rowHolder, out var rowShorthand) is not { } rows || Count("Column", "Width", out var columnHolder, out var columnShorthand) is not { } columns) return false;
        if (rows > 0 == columns > 0) return false;
        horizontal = columns > 0;
        holder = horizontal ? columnHolder : rowHolder;
        shorthand = horizontal ? columnShorthand : rowShorthand;
        if ((horizontal ? columns : rows) != children.Count) return false;
        if (holder is not null && !NothingBesideChildren(document, holder)) return false;
        var definitions = holder;
        if (grid.Children.Any(child => IsPropertyElement(child) && child != definitions && child.LocalName != "Grid.Resources")) return false;
        string along = horizontal ? "Column" : "Row", across = horizontal ? "Row" : "Column";
        for (int index = 0; index < children.Count; index++)
        {
            var child = children[index];
            var at = child.Attribute("Grid." + along)?.Value.Text.Trim() ?? "0";
            if (at != index.ToString(CultureInfo.InvariantCulture)) return false;
            if (child.Attribute($"Grid.{along}Span") is not null || child.Attribute($"Grid.{across}Span") is not null) return false;
            if (child.Attribute("Grid." + across) is { } other && other.Value.Text.Trim() != "0") return false;
            if (child.Children.Any(part => part.LocalName.StartsWith("Grid.", StringComparison.Ordinal))) return false;
        }
        return true;
    }

    private static XamlRefactoringOffer? OfferGridToStackPanel(Document document) =>
        document is { Element: { } grid, OnTag: true } && GridIsStack(document, grid, out _, out _, out _, out _) ? new(Kinds.GridToStackPanel, "Convert Grid to StackPanel") : null;

    private static XamlRefactoringResult ApplyGridToStackPanel(Document document)
    {
        if (document is not { Element: { } grid, OnTag: true } || !GridIsStack(document, grid, out var horizontal, out var children, out var holder, out var shorthand)) throw NotHere();
        var prefix = PrefixOf(grid);
        var edits = new EditSet(document);
        Rename(document, edits, grid, prefix + "StackPanel");
        if (horizontal) edits.Add(new TextEdit(grid.NameStart + grid.NameLength, 0, " Orientation=\"Horizontal\""));
        if (shorthand is not null) edits.Add(XamlInspections.Removal(document.Text, shorthand));
        if (holder is not null) edits.Add(XamlInspections.Removal(document.Text, holder.Start, holder.End));
        foreach (var resources in grid.Children.Where(child => child.LocalName == "Grid.Resources")) Rename(document, edits, resources, prefix + "StackPanel.Resources");
        foreach (var child in children)
            foreach (var attribute in child.Attributes.Where(attribute => attribute.Name is "Grid.Row" or "Grid.Column"))
                edits.Add(XamlInspections.Removal(document.Text, attribute));
        return edits.Result();
    }
}
