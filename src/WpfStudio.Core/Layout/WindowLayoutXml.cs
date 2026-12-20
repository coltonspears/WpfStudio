using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Core.Layout;

/// <summary>
/// Edits the docking layouts the window serialises (AvalonDock's XML layout: a <c>LayoutRoot</c> with a <c>RootPanel</c>,
/// four sides, <c>FloatingWindows</c> and <c>Hidden</c>). A named layout owns where the tool panes are; the document tabs
/// belong to the session, so applying a layout keeps the tabs that are open, in their order and split, as they are.
/// </summary>
public static class WindowLayoutXml
{
    private static readonly XName Root = "LayoutRoot", RootPanel = "RootPanel", Hidden = "Hidden", FloatingWindows = "FloatingWindows";
    private static readonly XName Anchorable = "LayoutAnchorable", Document = "LayoutDocument", AnchorablePane = "LayoutAnchorablePane", AnchorGroup = "LayoutAnchorGroup";
    private static readonly XName DocumentPane = "LayoutDocumentPane", DocumentPaneGroup = "LayoutDocumentPaneGroup";
    private static readonly XName DocumentWindow = "LayoutDocumentFloatingWindow", AnchorableWindow = "LayoutAnchorableFloatingWindow";
    private static readonly string[] SizeAttributes = ["DockWidth", "DockHeight", "DockMinWidth", "DockMinHeight"];

    /// <summary>
    /// <paramref name="layout"/> with the document area of <paramref name="current"/>: the same tabs in the same order and
    /// split, at the size the layout gives its document area. Tool panes that either one docked among the documents stay
    /// where the layout had them, after the tabs; a pane is never in the result twice.
    /// </summary>
    /// <exception cref="XmlException">The layout is not a docking layout.</exception>
    public static string KeepDocuments(string layout, string current)
    {
        var target = Parse(layout);
        XDocument now;
        try
        {
            now = Parse(current);
        }
        catch (XmlException)
        {
            return layout;
        }
        var targetAreas = DocumentAreas(target.Root!);
        var currentAreas = DocumentAreas(now.Root!);
        if (targetAreas.Count > 0 && currentAreas.Count > 0)
        {
            XElement? last = null;
            var placedTools = new List<(XElement Pane, List<XElement> Tools)>();
            for (var position = 0; position < targetAreas.Count; position++)
            {
                var area = targetAreas[position];
                if (position >= currentAreas.Count)
                {
                    area.Descendants(Document).Remove();
                    continue;
                }
                var tools = area.Descendants(Anchorable).ToList();
                var replacement = WithoutTools(new XElement(currentAreas[position]));
                foreach (var name in SizeAttributes) replacement.SetAttributeValue(name, area.Attribute(name)?.Value);
                if (FirstPane(replacement) is { } pane) placedTools.Add((pane, tools));
                area.ReplaceWith(replacement);
                last = replacement;
            }
            // More splits open than the layout has: their tabs join the last area rather than close.
            if (last is not null && FirstPane(last) is { } lastPane)
                foreach (var extra in currentAreas.Skip(targetAreas.Count)) lastPane.Add(extra.Descendants(Document).Select(document => new XElement(document)));
            foreach (var (pane, tools) in placedTools) pane.Add(tools);
        }
        else if (currentAreas.Count == 0) return layout;
        var floating = target.Root!.Element(FloatingWindows);
        floating?.Elements(DocumentWindow).Remove();
        var windows = now.Root!.Element(FloatingWindows)?.Elements(DocumentWindow).Select(window => WithoutTools(new XElement(window))).ToList() ?? [];
        if (windows.Count > 0)
        {
            if (floating is null)
            {
                floating = new XElement(FloatingWindows);
                if (target.Root.Element(Hidden) is { } hidden) hidden.AddBeforeSelf(floating); else target.Root.Add(floating);
            }
            floating.Add(windows);
        }
        RemoveDuplicates(target.Root);
        return target.ToString();
    }

    /// <summary>
    /// The layout with every tool pane hidden, each remembering the pane it was in, so that showing one again puts it back
    /// where it was. Panes that floated or auto-hid come back docked.
    /// </summary>
    public static string WithToolsHidden(string layout)
    {
        var document = Parse(layout);
        var root = document.Root!;
        var hidden = root.Element(Hidden);
        if (hidden is null) root.Add(hidden = new XElement(Hidden));
        var tools = root.Descendants(Anchorable).Where(tool => tool.Parent != hidden).ToList();
        var places = tools.Select(tool =>
        {
            var parent = tool.Parent!;
            var docked = (parent.Name == AnchorablePane || parent.Name == DocumentPane) && !tool.Ancestors(AnchorableWindow).Any() && !tool.Ancestors(DocumentWindow).Any();
            if (!docked) return (Id: (string?)null, Index: -1);
            if (parent.Attribute("Id")?.Value is not { Length: > 0 } id) parent.SetAttributeValue("Id", id = "wl-" + Guid.NewGuid().ToString("N"));
            return (Id: id, Index: parent.Elements().ToList().IndexOf(tool));
        }).ToList();
        for (var position = 0; position < tools.Count; position++)
        {
            var tool = tools[position];
            tool.SetAttributeValue("PreviousContainerId", places[position].Id);
            tool.SetAttributeValue("PreviousContainerIndex", places[position].Id is null ? null : places[position].Index.ToString(CultureInfo.InvariantCulture));
            tool.Remove();
            hidden.Add(tool);
        }
        root.Descendants(AnchorableWindow).Remove();
        root.Descendants(AnchorGroup).Where(group => !group.HasElements).Remove();
        return document.ToString();
    }

    /// <summary>The layout with one tool pane chosen in its tab group and its group at least <paramref name="minimumHeight"/> high, when that pane is docked.</summary>
    public static string WithToolSelected(string layout, string contentId, double minimumHeight)
    {
        var document = Parse(layout);
        var tool = document.Root!.Descendants(Anchorable).FirstOrDefault(candidate => candidate.Attribute("ContentId")?.Value == contentId && candidate.Parent?.Name == AnchorablePane && !candidate.Ancestors(Hidden).Any());
        if (tool?.Parent is not { } pane) return layout;
        foreach (var sibling in pane.Elements()) sibling.SetAttributeValue("IsSelected", null);
        tool.SetAttributeValue("IsSelected", "true");
        if (double.TryParse(pane.Attribute("DockHeight")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var height) && height < minimumHeight)
            pane.SetAttributeValue("DockHeight", minimumHeight.ToString(CultureInfo.InvariantCulture));
        return document.ToString();
    }

    /// <summary>The content ids of the tool panes the layout shows (docked, auto-hidden or floating), in layout order.</summary>
    public static IReadOnlyList<string> VisibleTools(string layout)
    {
        var root = Parse(layout).Root!;
        return [.. root.Descendants(Anchorable).Where(tool => !tool.Ancestors(Hidden).Any()).Select(tool => tool.Attribute("ContentId")?.Value).OfType<string>()];
    }

    /// <summary>The content ids of the documents in the layout's document area and floating document windows, in tab order.</summary>
    public static IReadOnlyList<string> Documents(string layout) =>
        [.. Parse(layout).Root!.Descendants(Document).Select(document => document.Attribute("ContentId")?.Value).OfType<string>()];

    private static XDocument Parse(string text)
    {
        var document = XDocument.Parse(text.TrimStart('\uFEFF'));
        if (document.Root?.Name != Root) throw new XmlException("This is not a window layout.");
        return document;
    }

    /// <summary>The outermost document panes and pane groups of the docked area: where the tabs are.</summary>
    private static List<XElement> DocumentAreas(XElement root) =>
        root.Element(RootPanel)?.Descendants().Where(element => (element.Name == DocumentPane || element.Name == DocumentPaneGroup)
            && !element.Ancestors().Any(ancestor => ancestor.Name == DocumentPane || ancestor.Name == DocumentPaneGroup)).ToList() ?? [];

    private static XElement? FirstPane(XElement area) => area.DescendantsAndSelf(DocumentPane).FirstOrDefault();

    private static XElement WithoutTools(XElement element)
    {
        element.Descendants(Anchorable).Remove();
        return element;
    }

    /// <summary>The window gives each pane and document one place; the first one, in the docked area before the hidden list, stays.</summary>
    private static void RemoveDuplicates(XElement root)
    {
        var documents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var document in root.Descendants(Document).ToList())
            if (document.Attribute("ContentId")?.Value is { } id && !documents.Add(id)) document.Remove();
        var tools = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tool in root.Descendants(Anchorable).ToList())
            if (tool.Attribute("ContentId")?.Value is { } id && (documents.Contains(id) || !tools.Add(id))) tool.Remove();
    }
}
