using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.Core.Layout;

namespace WpfStudio.Core.Tests;

public sealed class WindowLayoutTests
{
    /// <summary>The shape of the window's own default layout, as the docking serialiser writes it.</summary>
    private const string DefaultLayout = """
        <?xml version="1.0" encoding="utf-8"?>
        <LayoutRoot xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
          <RootPanel Orientation="Vertical">
            <LayoutPanel Orientation="Horizontal">
              <LayoutAnchorablePane DockWidth="264" DockMinWidth="180">
                <LayoutAnchorable Title="Solution Explorer" ContentId="Explorer" IsSelected="true" />
                <LayoutAnchorable Title="File Groups" ContentId="FileGroups" />
              </LayoutAnchorablePane>
              <LayoutDocumentPane>
                <LayoutDocument Title="Start" ContentId="Welcome" CanClose="false" />
              </LayoutDocumentPane>
              <LayoutAnchorablePane DockWidth="340" DockMinWidth="260">
                <LayoutAnchorable Title="WPF Explorer" ContentId="WpfTools" IsSelected="true" />
                <LayoutAnchorable Title="Agents" ContentId="Agents" />
              </LayoutAnchorablePane>
            </LayoutPanel>
            <LayoutAnchorablePane DockHeight="230" DockMinHeight="110">
              <LayoutAnchorable Title="Output" ContentId="Output" IsSelected="true" />
              <LayoutAnchorable Title="Problems" ContentId="Problems" />
              <LayoutAnchorable Title="Debugger" ContentId="Debugger" />
            </LayoutAnchorablePane>
          </RootPanel>
          <TopSide />
          <RightSide />
          <LeftSide />
          <BottomSide />
          <FloatingWindows />
          <Hidden />
        </LayoutRoot>
        """;

    /// <summary>Later in a session: two splits of editors, the Agents pane dragged among them, a floating editor, Problems hidden.</summary>
    private const string SessionLayout = """
        <LayoutRoot>
          <RootPanel Orientation="Horizontal">
            <LayoutDocumentPaneGroup Orientation="Horizontal" DockWidth="700">
              <LayoutDocumentPane Id="left">
                <LayoutDocument Title="b.cs" ContentId="C:\work\b.cs" />
                <LayoutDocument Title="a.cs" ContentId="C:\work\a.cs" IsSelected="true" />
                <LayoutAnchorable Title="Agents" ContentId="Agents" />
              </LayoutDocumentPane>
              <LayoutDocumentPane Id="right">
                <LayoutDocument Title="Git" ContentId="Git" />
              </LayoutDocumentPane>
            </LayoutDocumentPaneGroup>
            <LayoutAnchorablePane DockWidth="300">
              <LayoutAnchorable Title="Output" ContentId="Output" />
            </LayoutAnchorablePane>
          </RootPanel>
          <FloatingWindows>
            <LayoutDocumentFloatingWindow>
              <LayoutDocumentPaneGroup>
                <LayoutDocumentPane><LayoutDocument Title="c.xaml" ContentId="C:\work\c.xaml" /></LayoutDocumentPane>
              </LayoutDocumentPaneGroup>
            </LayoutDocumentFloatingWindow>
          </FloatingWindows>
          <Hidden>
            <LayoutAnchorable Title="Problems" ContentId="Problems" />
          </Hidden>
        </LayoutRoot>
        """;

    private static string NewDirectory() => Path.Combine(Path.GetTempPath(), "WpfStudio.Core.Tests", "layouts-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void NamesAreCleanedCheckedAndSuggestedWithoutRegardToCase()
    {
        Assert.Equal("Big screen", WindowLayoutNames.Clean("  Big \t screen "));
        Assert.Equal("Type a name for the layout.", WindowLayoutNames.Problem(WindowLayoutNames.Clean("   ")));
        Assert.NotNull(WindowLayoutNames.Problem(new string('x', WindowLayoutNames.MaxLength + 1)));
        Assert.NotNull(WindowLayoutNames.Problem("tab\u0001"));
        Assert.Null(WindowLayoutNames.Problem("Review · wide"));
        Assert.Equal("My layout", WindowLayoutNames.FreeName(["Default", "Debugging"]));
        Assert.Equal("My layout 3", WindowLayoutNames.FreeName(["my LAYOUT", "My layout 2"]));
        Assert.True(WindowLayoutNames.IsBuiltIn("focus"));
        Assert.False(WindowLayoutNames.IsBuiltIn("Focus mode"));
    }

    [Fact]
    public void DebuggingComesBeforeTestsAndTestsBeforeXamlAndAnOffOrMissingRuleFallsThrough()
    {
        string[] layouts = ["Default", "Debugging", "Focus", "Design"];
        var rules = new WindowLayoutRules { WhileTesting = "Focus", WhenXamlActive = "design" };
        Assert.Equal("Debugging", WindowLayoutDecision.Choose(rules, new(true, true, true), layouts));
        Assert.Equal("Focus", WindowLayoutDecision.Choose(rules, new(false, true, true), layouts));
        Assert.Equal("Design", WindowLayoutDecision.Choose(rules, new(false, false, true), layouts));
        Assert.Null(WindowLayoutDecision.Choose(rules, new(false, false, false), layouts));
        Assert.Equal("Focus", WindowLayoutDecision.Choose(rules with { WhileDebugging = null }, new(true, true, false), layouts));
        Assert.Null(WindowLayoutDecision.Choose(rules with { WhileDebugging = "Gone" }, new(true, false, false), layouts));
        Assert.Null(WindowLayoutDecision.Choose(new WindowLayoutRules(), new(false, true, true), layouts));
    }

    [Fact]
    public void OnlyTheDebuggingRuleIsOnUntilChangedAndAnExplicitOffStaysOff()
    {
        Assert.Equal(new WindowLayoutRules { WhileDebugging = "Debugging" }, JsonSerializer.Deserialize<WindowLayoutRules>("{}"));
        Assert.Null(JsonSerializer.Deserialize<WindowLayoutRules>("""{"WhileDebugging":null}""")!.WhileDebugging);
        var rules = new WindowLayoutRules { WhileTesting = "Wide", WhenXamlActive = "wide" };
        Assert.Equal(new WindowLayoutRules { WhileTesting = "Tall", WhenXamlActive = "Tall" }, rules.Renamed("WIDE", "Tall"));
        Assert.Equal(new WindowLayoutRules { WhileDebugging = null }, rules.Within(["Default"]));
    }

    [Fact]
    public async Task AFreshStoreListsTheBuiltInLayoutsAndSavesNamedOnesInOrderAcrossSessions()
    {
        var directory = NewDirectory();
        try
        {
            var store = new WindowLayoutStore(directory);
            var fresh = await store.LoadAsync();
            Assert.Equal(["Default", "Debugging", "Focus"], fresh.Names);
            Assert.All(fresh.Layouts, layout => Assert.True(layout.IsBuiltIn && !layout.IsSaved));
            Assert.Equal("Debugging", fresh.Rules.WhileDebugging);
            Assert.False(Directory.Exists(directory)); // Reading writes nothing.
            Assert.Null(await store.ReadAsync("Debugging"));

            await store.SaveAsync("  Wide   review ", "<LayoutRoot>wide</LayoutRoot>");
            await store.SaveAsync("Focus", "<LayoutRoot>focus</LayoutRoot>");
            var saved = await store.SaveAsync("WIDE REVIEW", "<LayoutRoot>wider</LayoutRoot>");
            Assert.Equal(["Default", "Debugging", "Focus", "Wide review"], saved.Names);
            Assert.True(saved.Find("focus")!.IsSaved);
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync("default", "<LayoutRoot />"));
            await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(" ", "<LayoutRoot />"));

            var reopened = new WindowLayoutStore(directory);
            Assert.Equal(saved.Names, (await reopened.LoadAsync()).Names);
            Assert.Equal("<LayoutRoot>wider</LayoutRoot>", await reopened.ReadAsync("wide review"));
            Assert.Equal("<LayoutRoot>focus</LayoutRoot>", await reopened.ReadAsync("Focus"));
            Assert.Equal(["focus.xml", "layouts.json", "wide-review.xml"], Directory.GetFiles(directory).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task RenamingDeletingAndMovingKeepTheRulesPointingAtRealLayouts()
    {
        var directory = NewDirectory();
        try
        {
            var store = new WindowLayoutStore(directory);
            await store.SaveAsync("Wide", "<LayoutRoot>wide</LayoutRoot>");
            await store.SaveAsync("Tall", "<LayoutRoot>tall</LayoutRoot>");
            await store.SaveRulesAsync(new() { WhileDebugging = "wide", WhileTesting = "Tall", WhenXamlActive = "Nowhere" });
            var renamed = await store.RenameAsync("wide", "Very wide");
            Assert.Equal(new WindowLayoutRules { WhileDebugging = "Very wide", WhileTesting = "Tall" }, renamed.Rules);
            Assert.Equal("<LayoutRoot>wide</LayoutRoot>", await store.ReadAsync("Very wide"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.RenameAsync("Very wide", "TALL"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.RenameAsync("Focus", "Zen"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.DeleteAsync("Debugging"));
            Assert.Equal("very wide", (await store.RenameAsync("Very wide", "very wide")).Layouts[3].Name);

            var moved = await store.MoveAsync("Tall", 0);
            Assert.Equal(["Tall", "Default", "Debugging", "Focus", "very wide"], moved.Names);
            Assert.Equal(["Tall", "Default", "Debugging", "very wide", "Focus"], (await store.MoveAsync("Focus", 99)).Names);

            var deleted = await store.DeleteAsync("TALL");
            Assert.Equal(["Default", "Debugging", "very wide", "Focus"], deleted.Names);
            Assert.Null(deleted.Rules.WhileTesting);
            Assert.False(File.Exists(Path.Combine(directory, "tall.xml")));
            Assert.Equal(deleted, await new WindowLayoutStore(directory).LoadAsync(), new CatalogComparer());
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task ADamagedOrForeignIndexNeverReadsOutsideItsFolderAndKeepsTheBuiltInLayouts()
    {
        var directory = NewDirectory();
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, "layouts.json"), """
                {"Layouts":[{"Name":"Evil","File":"..\\..\\secret.xml"},{"Name":"Default","File":"default.xml"},{"Name":"Mine","File":"mine.xml"},{"Name":"mine","File":"other.xml"},null],
                 "Rules":{"WhileDebugging":"Evil","WhileTesting":"MINE"}}
                """);
            var catalog = await new WindowLayoutStore(directory).LoadAsync();
            Assert.Equal(["Default", "Debugging", "Focus", "Mine"], catalog.Names);
            Assert.False(catalog.Find("Default")!.IsSaved);
            Assert.Equal(new WindowLayoutRules { WhileDebugging = null, WhileTesting = "Mine" }, catalog.Rules);

            await File.WriteAllTextAsync(Path.Combine(directory, "layouts.json"), "{ not json");
            Assert.Equal(["Default", "Debugging", "Focus"], (await new WindowLayoutStore(directory).LoadAsync()).Names);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void FileNamesAreLowerCaseHyphenatedAndUnique()
    {
        Assert.Equal("wide-review.xml", WindowLayoutStore.FileNameFor("Wide  review!", []));
        Assert.Equal("wide-review-2.xml", WindowLayoutStore.FileNameFor("Wide review", ["WIDE-REVIEW.xml"]));
        Assert.Equal("layout.xml", WindowLayoutStore.FileNameFor("Отладка", []));
        Assert.Equal("layouts-2.xml", WindowLayoutStore.FileNameFor("Layouts", ["layouts.xml"]));
        Assert.True(WindowLayoutStore.FileNameFor(new string('a', 60), []).Length <= 44);
    }

    [Fact]
    public void ApplyingALayoutKeepsTheSessionsTabsInOrderAndTheLayoutsToolPanes()
    {
        var merged = WindowLayoutXml.KeepDocuments(DefaultLayout, SessionLayout);
        // Every tab, in order, and the split, the floating editor and the Git workbench with them; the Start tab is gone as it is from the session.
        Assert.Equal([@"C:\work\b.cs", @"C:\work\a.cs", "Git", @"C:\work\c.xaml"], WindowLayoutXml.Documents(merged));
        var root = XDocument.Parse(merged).Root!;
        var group = Assert.Single(root.Element("RootPanel")!.Descendants("LayoutDocumentPaneGroup"));
        Assert.Equal(["left", "right"], group.Elements("LayoutDocumentPane").Select(pane => (string?)pane.Attribute("Id")));
        Assert.Null(group.Attribute("DockWidth")); // The layout's size for its document area, which had none.
        Assert.Equal("true", (string?)group.Descendants("LayoutDocument").Single(d => (string?)d.Attribute("Title") == "a.cs").Attribute("IsSelected"));
        // Where the tool panes are is the layout's: all of its panes, once each, Agents back in its side pane, Problems shown.
        Assert.Equal(["Explorer", "FileGroups", "WpfTools", "Agents", "Output", "Problems", "Debugger"], WindowLayoutXml.VisibleTools(merged));
        Assert.Empty(root.Element("Hidden")!.Elements());
        Assert.Single(root.Element("FloatingWindows")!.Elements("LayoutDocumentFloatingWindow"));
    }

    [Fact]
    public void ToolsTheLayoutDockedAmongDocumentsStayThereAfterTheTabsAndExtraSplitsKeepTheirTabs()
    {
        // The layout keeps Search among its one document pane's tabs; the session has two document panes side by side.
        var layout = DefaultLayout.Replace("<LayoutDocument Title=\"Start\" ContentId=\"Welcome\" CanClose=\"false\" />", "<LayoutDocument Title=\"Start\" ContentId=\"Welcome\" /><LayoutAnchorable Title=\"Search\" ContentId=\"Search\" />");
        const string session = """
            <LayoutRoot><RootPanel Orientation="Horizontal">
              <LayoutDocumentPane><LayoutDocument Title="a.cs" ContentId="a" /><LayoutAnchorable Title="Agents" ContentId="Agents" /></LayoutDocumentPane>
              <LayoutDocumentPane><LayoutDocument Title="b.cs" ContentId="b" /></LayoutDocumentPane>
            </RootPanel><Hidden /></LayoutRoot>
            """;
        var merged = XDocument.Parse(WindowLayoutXml.KeepDocuments(layout, session)).Root!;
        var pane = Assert.Single(merged.Element("RootPanel")!.Descendants("LayoutDocumentPane"));
        // The second pane had no place in the layout: its tab joined the first rather than closing, and Search follows the tabs.
        Assert.Equal(["a", "b", "Search"], pane.Elements().Select(element => (string?)element.Attribute("ContentId")));
        Assert.Equal(["LayoutDocument", "LayoutDocument", "LayoutAnchorable"], pane.Elements().Select(element => element.Name.LocalName));
        Assert.Single(merged.Descendants("LayoutAnchorable"), tool => (string?)tool.Attribute("ContentId") == "Agents");
        // A layout with more document panes than the session keeps them, empty.
        var fewer = XDocument.Parse(WindowLayoutXml.KeepDocuments(session, DefaultLayout)).Root!;
        Assert.Equal(["Welcome"], WindowLayoutXml.Documents(fewer.ToString()));
        Assert.Equal(2, fewer.Descendants("LayoutDocumentPane").Count());
    }

    [Fact]
    public void TheFocusLayoutHidesEveryToolPaneWhereItCanComeBackAndKeepsTheDocuments()
    {
        var withAutoHide = DefaultLayout.Replace("<LeftSide />", "<LeftSide><LayoutAnchorGroup><LayoutAnchorable Title=\"Tests\" ContentId=\"Tests\" /></LayoutAnchorGroup></LeftSide>");
        var focus = WindowLayoutXml.WithToolsHidden(withAutoHide);
        Assert.Empty(WindowLayoutXml.VisibleTools(focus));
        Assert.Equal(["Welcome"], WindowLayoutXml.Documents(focus));
        var root = XDocument.Parse(focus).Root!;
        Assert.Empty(root.Descendants("LayoutAnchorGroup"));
        var hidden = root.Element("Hidden")!.Elements("LayoutAnchorable").ToDictionary(tool => (string)tool.Attribute("ContentId")!);
        Assert.Equal(8, hidden.Count);
        var bottom = root.Element("RootPanel")!.Elements("LayoutAnchorablePane").Single();
        Assert.False(bottom.HasElements);
        Assert.Equal((string?)bottom.Attribute("Id"), (string?)hidden["Debugger"].Attribute("PreviousContainerId"));
        Assert.Equal("2", (string?)hidden["Debugger"].Attribute("PreviousContainerIndex"));
        Assert.Null(hidden["Tests"].Attribute("PreviousContainerId"));
        // Panes keep distinct ids, so each tool returns to its own.
        Assert.Equal(3, hidden.Values.Select(tool => (string?)tool.Attribute("PreviousContainerId")).OfType<string>().Distinct().Count());
    }

    [Fact]
    public void TheDebuggingLayoutChoosesTheDebuggerTabAndGivesItRoom()
    {
        var debugging = XDocument.Parse(WindowLayoutXml.WithToolSelected(DefaultLayout, "Debugger", 320)).Root!;
        var bottom = debugging.Element("RootPanel")!.Elements("LayoutAnchorablePane").Single();
        Assert.Equal("320", (string?)bottom.Attribute("DockHeight"));
        Assert.Equal(["Debugger"], bottom.Elements().Where(tool => (string?)tool.Attribute("IsSelected") == "true").Select(tool => (string?)tool.Attribute("ContentId")));
        var tall = DefaultLayout.Replace("DockHeight=\"230\"", "DockHeight=\"410.5\"");
        Assert.Contains("DockHeight=\"410.5\"", WindowLayoutXml.WithToolSelected(tall, "Debugger", 320));
        Assert.Same(DefaultLayout, WindowLayoutXml.WithToolSelected(DefaultLayout, "Nothing", 320));
    }

    [Fact]
    public void SomethingThatIsNotALayoutIsRefusedAndABrokenCurrentArrangementLeavesTheLayoutAlone()
    {
        Assert.Throws<XmlException>(() => WindowLayoutXml.KeepDocuments("<Settings />", DefaultLayout));
        Assert.Throws<XmlException>(() => WindowLayoutXml.WithToolsHidden("not xml"));
        Assert.Same(DefaultLayout, WindowLayoutXml.KeepDocuments(DefaultLayout, "<broken"));
        Assert.Equal(["Welcome"], WindowLayoutXml.Documents("\uFEFF" + DefaultLayout));
        // The window gives a pane one place: a layout that lists one twice keeps the docked one.
        var twice = DefaultLayout.Replace("<Hidden />", "<Hidden><LayoutAnchorable Title=\"Output\" ContentId=\"Output\" /></Hidden>");
        var merged = XDocument.Parse(WindowLayoutXml.KeepDocuments(twice, SessionLayout)).Root!;
        Assert.Single(merged.Descendants("LayoutAnchorable"), tool => (string?)tool.Attribute("ContentId") == "Output");
        Assert.Empty(merged.Element("Hidden")!.Elements());
    }

    private sealed class CatalogComparer : IEqualityComparer<WindowLayoutCatalog>
    {
        public bool Equals(WindowLayoutCatalog? x, WindowLayoutCatalog? y) => x is not null && y is not null && x.Layouts.SequenceEqual(y.Layouts) && x.Rules == y.Rules;
        public int GetHashCode(WindowLayoutCatalog obj) => obj.Layouts.Count;
    }
}
