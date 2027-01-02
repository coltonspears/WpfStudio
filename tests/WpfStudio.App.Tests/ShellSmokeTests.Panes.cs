using System.IO;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AvalonDock;
using AvalonDock.Layout;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Behaviors;
using WpfStudio.App.Controls.Diff;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;
using WpfStudio.Runtime.Design;

namespace WpfStudio.App.Tests;

public sealed partial class ShellSmokeTests
{
    /// <summary>
    /// Each retained pane comes from its view model's template and keeps the content id its saved layouts use. Tab switches,
    /// closing and reopening, and a layout round trip move the same views; their native child windows (the preview surface,
    /// the terminal's WebView2) must survive those moves rather than be rebuilt. A retained pane's view is built when the
    /// pane is first shown, inside a holder that the layout places; the view must be the same one after every move too.
    /// </summary>
    private async Task VerifyRetainedPanesAsync(string layoutPath, DockingManager manager, ShellViewModel shell)
    {
        LayoutContent Placed(string id) => manager.Layout.Descendents().OfType<LayoutContent>().Single(item => item.ContentId == id);
        async Task<FrameworkElement> ShowAsync(string id)
        {
            shell.ShowToolCommand.Execute(id); await Idle();
            return Assert.IsAssignableFrom<FrameworkElement>(Placed(id).Content);
        }
        Assert.Equal(["Packages", "Git", "DevOps", "Profiler", "Performance", "ApiClient", "Extensions", "Designer", "LiveInspection"], shell.RetainedPanes.Select(pane => pane.ContentId));
        var ids = shell.RetainedPanes.Select(pane => pane.ContentId).Append("Terminal").ToArray();
        var views = new Dictionary<string, FrameworkElement>();
        var built = new Dictionary<string, UserControl>();
        foreach (var pane in shell.RetainedPanes)
        {
            var view = await ShowAsync(pane.ContentId);
            Assert.Same(pane.Model, view.DataContext);
            Assert.Equal(pane.Title, Placed(pane.ContentId).Title);
            Assert.True(view.IsVisible, pane.ContentId);
            views[pane.ContentId] = view;
            built[pane.ContentId] = Descendants<UserControl>(view).First();
            Assert.Same(pane.Model, built[pane.ContentId].DataContext);
        }
        await UntilAsync(() => shell.Features.Extensions.Gallery.Rows.Count == 1, "The gallery's list is shown");
        views["Terminal"] = await ShowAsync("Terminal");
        await shell.Terminal.NewSessionCommand.ExecuteAsync(null);
        // A machine without the WebView2 runtime shows a message instead, and there is no browser to move.
        var browser = await TerminalBrowserAsync(views["Terminal"]);
        // The profile is this shell's own. One shared with a running WpfStudio is refused to a test host, and then every showing of the pane builds another browser that fails.
        if (browser is not null) Assert.True(Directory.Exists(Path.Combine(shell.DataFolder, "WebView2")), "The terminal's browser keeps its profile outside the shell's data folder.");
        else output.WriteLine("The terminal has no browser: " + string.Join(" ", Descendants<WpfStudio.Runtime.Terminal.TerminalSurface>(views["Terminal"]).SelectMany(surface => Descendants<TextBlock>(surface)).Select(text => text.Text)));
        var hosts = new Dictionary<string, System.Windows.Interop.HwndHost[]>();
        foreach (var id in ids)
        {
            await ShowAsync(id);
            hosts[id] = Descendants<System.Windows.Interop.HwndHost>(views[id]).ToArray();
            output.WriteLine($"{id}: {hosts[id].Length} native child window(s)");
        }
        async Task AssertUnchangedAsync(string step)
        {
            foreach (var id in ids)
            {
                Assert.Same(views[id], await ShowAsync(id));
                Assert.True(views[id].IsVisible, $"{id} after {step}");
                Assert.Equal(hosts[id], Descendants<System.Windows.Interop.HwndHost>(views[id]));
                if (built.TryGetValue(id, out var first)) Assert.Same(first, Descendants<UserControl>(views[id]).First());
            }
            if (browser is not null) { await ShowAsync("Terminal"); Assert.NotNull(browser.CoreWebView2); }
        }
        await AssertUnchangedAsync("switching tabs");

        await ShowAsync("Git");
        await shell.CloseActiveCommand.ExecuteAsync(null); await Idle();
        Assert.DoesNotContain(manager.Layout.Descendents().OfType<LayoutDocument>(), document => document.ContentId == "Git");
        await AssertUnchangedAsync("reopening a closed workbench");

        shell.SaveLayoutCommand.Execute(null);
        var saved = File.ReadAllText(layoutPath);
        foreach (var id in ids) Assert.Contains($"ContentId=\"{id}\"", saved);
        DockingBehavior.RestoreLayout(manager); await Idle();
        await AssertUnchangedAsync("restoring the layout");

        shell.ResetLayoutCommand.Execute(null); await Idle();
        await AssertUnchangedAsync("resetting the layout");

        string[] Docked() => [.. manager.Layout.Descendents().OfType<LayoutAnchorable>().Where(pane => pane is { IsVisible: true, IsAutoHidden: false }).Select(pane => pane.ContentId)];
        var docked = Docked();
        shell.SaveLayoutCommand.Execute(null);
        saved = File.ReadAllText(layoutPath);
        shell.ToggleToolPanesCommand.Execute(null); await Idle();
        Assert.Empty(Docked());
        // What is saved meanwhile is the arrangement to come back to.
        shell.SaveLayoutCommand.Execute(null);
        Assert.Equal(XDocument.Parse(saved).Descendants("LayoutAnchorSide").Descendants().Count(), XDocument.Load(layoutPath).Descendants("LayoutAnchorSide").Descendants().Count());
        Assert.Equal(Arrangement(XDocument.Parse(saved)), Arrangement(XDocument.Load(layoutPath)));
        Assert.Empty(Docked());
        // And what is moved meanwhile belongs to it.
        var moved = manager.Layout.Descendents().OfType<LayoutAnchorable>().First(pane => pane.ContentId == "Output");
        moved.ToggleAutoHide(); await Idle();
        var group = (LayoutAnchorablePane)moved.Parent;
        int place = group.IndexOfChild(moved);
        group.MoveChild(place, 1 - Math.Min(place, 1)); await Idle();
        var brought = Docked();
        shell.SaveLayoutCommand.Execute(null);
        var arranged = Arrangement(XDocument.Load(layoutPath));
        Assert.NotEqual(Arrangement(XDocument.Parse(saved)), arranged);
        Assert.Equal(Arrangement(XDocument.Parse(saved)).Order(), arranged.Order());
        Assert.Equal(brought, Docked());
        group.MoveChild(group.IndexOfChild(moved), place); await Idle();
        shell.ToggleToolPanesCommand.Execute(null); await Idle();
        Assert.Equal(docked, Docked());

        // The docked panes in their order, with the ones in front marked.
        static string[] Arrangement(XDocument layout) => [.. layout.Descendants("LayoutAnchorable").Where(pane => pane.Parent!.Name.LocalName == "LayoutAnchorablePane").Select(pane => $"{pane.Attribute("ContentId")?.Value} {pane.Attribute("IsSelected")?.Value}")];
        await AssertUnchangedAsync("putting the tool panes away and back");
        await shell.Terminal.CloseSessionCommand.ExecuteAsync(null);
    }

    private static async Task<Microsoft.Web.WebView2.Wpf.WebView2?> TerminalBrowserAsync(FrameworkElement terminal)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            if (Descendants<Microsoft.Web.WebView2.Wpf.WebView2>(terminal).FirstOrDefault() is { CoreWebView2: not null } browser) return browser;
            await Task.Delay(50);
        }
        return null;
    }

    /// <summary>The popups' cards get their templates and brushes from the application's resources.</summary>
    private static async Task VerifyEditorPopupsAsync(string root)
    {
        var now = DateTimeOffset.Now;
        var commit = new BlameLine("0123456789abcdef", "Ada Lovelace", "ada@example.invalid", now.AddDays(-3), "Fix the parser");
        var nothing = new RelayCommand(() => { });
        var history = BlameHistoryCard.Create("ParseAsync", 4, 9, new([new(commit, 2)], 1), now, nothing, nothing);
        var change = LineChangeCard.Create(new(LineChangeKind.Modified, 1, 1, "committed text\nsecond line"), true, nothing, nothing);
        foreach (var (card, name, label) in new (object, string, string)[] { (history, "blame-history", "Show change"), (change, "line-change", "Revert change") })
        {
            var view = new ContentPresenter { Content = card };
            view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            view.Arrange(new Rect(view.DesiredSize));
            await Idle();
            Assert.Contains(Descendants<Button>(view), button => (string)button.Content == label);
            Screenshot(view, Path.Combine(root, $"artifacts/screenshots/{name}.png"));
        }
    }

    /// <summary>Selecting in the explorer reaches its view model, which starts with nothing selected, and a focus request lands once the pane is up.</summary>
    private static async Task VerifySelectionAndFocusRequestsAsync(Window window, ShellViewModel shell)
    {
        var node = shell.Explorer.Nodes[0];
        node.IsSelected = true; await Idle();
        Assert.Same(node, shell.Explorer.SelectedNode);

        // An editable box with the workspace's earlier searches; focusing it puts the caret in its text.
        var search = (ComboBox)window.FindName("SearchBox");
        shell.FindInWorkspaceCommand.Execute(null); await Idle();
        Assert.True(search.IsVisible);
        Assert.True(search.IsKeyboardFocusWithin);
        Assert.False(shell.IsSearchFocusRequested);
    }

    private static async Task VerifyDesignerPaneFilterAsync(IUiDispatcher dispatcher)
    {
        await using var first = new DesignerViewModel(new PreviewClient(null), dispatcher);
        await using var second = new DesignerViewModel(new PreviewClient(null), dispatcher);
        var pane = new DesignerPane { DataContext = first };
        var firstView = CollectionViewSource.GetDefaultView(first.Properties);
        var secondView = CollectionViewSource.GetDefaultView(second.Properties);
        Assert.NotNull(firstView.Filter);

        pane.DataContext = second;
        Assert.Null(firstView.Filter);
        var property = new PreviewProperty("Width", "System.Double", "10", "Local", false, false, false, true);
        first.PropertyFilter = "no such property";
        Assert.True(secondView.Filter(property));
        second.PropertyFilter = "no such property";
        Assert.False(secondView.Filter(property));

        pane.DataContext = null;
        Assert.Null(secondView.Filter);
    }

    /// <summary>The mode asked for survives a view too narrow to honour it, and the options never overwrite it.</summary>
    private static async Task VerifyDiffModeAsync()
    {
        var view = new DiffView { Before = "first\nsame", After = "second\nsame" };
        var host = new Window { Width = 1100, Height = 500, Content = view, ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
        host.Show();
        try
        {
            await Idle();
            var split = (System.Windows.Controls.RadioButton)view.FindName("SideBySideOption");
            var inline = (System.Windows.Controls.RadioButton)view.FindName("InlineOption");
            Assert.Equal(DiffViewMode.SideBySide, view.EffectiveMode);
            Assert.True(view.ShowsSplit);
            Assert.True(split.IsChecked);

            inline.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
            await Idle();
            Assert.Equal(DiffViewMode.Inline, view.Mode);
            Assert.False(view.ShowsSplit);
            split.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
            await Idle();
            Assert.Equal(DiffViewMode.SideBySide, view.Mode);
            Assert.True(view.ShowsSplit);

            host.Width = 600;
            await Idle();
            Assert.Equal(DiffViewMode.SideBySide, view.Mode);
            Assert.Equal(DiffViewMode.Inline, view.EffectiveMode);
            Assert.False(view.ShowsSplit);
            Assert.True(inline.IsChecked);
            Assert.False(split.IsChecked);
            Assert.False(split.IsEnabled);

            host.Width = 1100;
            await Idle();
            Assert.Equal(DiffViewMode.SideBySide, view.EffectiveMode);
            Assert.True(view.ShowsSplit);
            Assert.True(split.IsChecked);
            Assert.False(inline.IsChecked);
            Assert.True(split.IsEnabled);

            view.Mode = DiffViewMode.Inline;
            await Idle();
            Assert.True(inline.IsChecked);
            Assert.False(view.ShowsSplit);
            view.Mode = DiffViewMode.SideBySide;
            await Idle();
            Assert.True(split.IsChecked);
            Assert.True(view.ShowsSplit);
        }
        finally { host.Close(); }
    }

    private static async Task VerifyLargeDiffsAsync()
    {
        static string Lines(string text) => string.Join('\n', Enumerable.Range(0, 30_000).Select(index => $"{text} {index}"));
        static async Task UntilAsync(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddMinutes(1);
            while (!condition())
            {
                Assert.True(DateTime.UtcNow < deadline, "The diff did not arrive.");
                await Task.Delay(20);
            }
        }
        var view = new DiffView { Before = Lines("same"), After = Lines("same") + "\nlast" };
        await UntilAsync(() => view.Diff is { NewLineCount: 30_001 });

        // A large comparison still running gives way to the next one, and its result never replaces it.
        view.Before = Lines("first");
        view.After = Lines("second");
        await Idle();
        view.Before = "old";
        view.After = "new";
        await UntilAsync(() => view.Diff is { OldLineCount: 1 });
        await Task.Delay(500);
        Assert.Equal(1, view.Diff!.OldLineCount);

        // Indentation alone stops being a change when white space is ignored, and is one again afterwards.
        view.After = "  old";
        await UntilAsync(() => view.Diff is { IsIdentical: false } diff && diff.Rows[0].NewText == "  old");
        view.IgnoreWhitespace = true;
        await UntilAsync(() => view.Diff is { IsIdentical: true });
        view.IgnoreWhitespace = false;
        await UntilAsync(() => view.Diff is { IsIdentical: false });
    }
}
