using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.Features.Git;
using WpfStudio.App.Features.Showcase;
using WpfStudio.App.ViewModels;
using WpfStudio.App.Views;
using WpfStudio.App.Views.Shell;
using WpfStudio.Contracts;
using WpfStudio.Workspace;

namespace WpfStudio.App.Tests;

/// <summary>
/// The user guide's first scene: what is new in the latest version, shown in a small shop of several projects and solutions that the
/// scene writes itself. For the next version, replace the beats and give the clip its new title in plan.json.
/// </summary>
public sealed partial class ShellSmokeTests
{
    private static Dictionary<string, Func<GuideStage, GuideRecorder, Task>> WhatsNewGuideScenes() => new()
    {
        ["whats-new"] = RecordWhatsNewAsync,
    };

    private static async Task RecordWhatsNewAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        using var mouse = ShopNoMouse();
        var shell = stage.Shell;
        var explorer = shell.Explorer;
        var folder = await ShopAsync(stage);
        var (shop, tools) = (Path.Combine(folder, "Shop.sln"), Path.Combine(folder, "ShopTools.sln"));
        using var open = ShopKeepPopupsOpen(stage);
        try
        {
            recorder.Beat("What's new in version 0.1.68",
                "Welcome to WpfStudio zero point one point sixty-eight. Here is what's new: quicker ways around your solutions, projects and branches, sample data for your views, and narrated videos of your own controls.");
            await recorder.Hold(3);

            recorder.Beat("Solutions you opened before show at once. Language services start behind them.",
                "Open a solution you had open before, and its projects are there right away. Language services start behind it, so you can begin to read while they load.");
            var recent = recorder.Find<Button>(button => button.Command == shell.OpenRecentCommand && button.CommandParameter as string == tools);
            recorder.Focus(80, recent, recorder.Find<TextBlock>(text => text.Text == "RECENT"));
            await recorder.Click(recent, () =>
            {
                shell.OpenRecentCommand.Execute(tools);
                GuidePumpUntil(() => ShopIsOpen(shell, tools), 60, () => "the solution");
                recorder.Focus((Rect?)null);
            }, 1);
            await recorder.Until(() => !shell.IsBusy && !shell.IsProjectModelRefreshing, "the solution to settle", 120);
            await recorder.Hold(1.5);

            recorder.Beat("Click the solution in the status bar, or press Ctrl+Alt+O, to switch to another.",
                "To move to another solution, click its name in the status bar, or press Control, Alt, O. You get the ones you used last, and the others in the same repository.");
            var switcher = recorder.Named<Button>("Switch solution");
            recorder.Focus(new Rect(0, 640, 440, 240));
            await recorder.Click(switcher, () =>
            {
                shell.Solutions.ShowCommand.Execute(null);
                GuidePumpUntil(() => shell.Solutions.Solutions.Count == 3 && shell.Solutions.Solutions.All(row => row.Branch is not null), 20, () => "the solutions");
                recorder.Focus(40, recorder.Find<SolutionSwitcherView>(), switcher);
            }, 2.2);
            var solutions = recorder.Named<ListBox>("Solutions");
            var row = shell.Solutions.Solutions.First(row => row.FullPath == shop);
            await recorder.Click(GuideContainer(solutions, row), () =>
            {
                shell.Solutions.OpenCommand.Execute(row);
                GuidePumpUntil(() => ShopIsOpen(shell, shop), 60, () => "the other solution");
                recorder.Focus((Rect?)null);
            }, 1);
            await recorder.Until(() => !shell.IsBusy && !shell.IsProjectModelRefreshing, "the other solution to settle", 120);
            await recorder.Hold(1);

            recorder.Beat("Projects are sorted by name. Right-click one and choose Pin to top.",
                "Projects are now sorted by name. Right-click the one you use most, and choose Pin to top.");
            var pane = recorder.Find<SolutionExplorerPane>();
            recorder.Focus(GuideExplorerArea(stage, pane) with { Width = 760, Height = 420 });
            await recorder.Hold(1);
            await ShopTreeMenuAsync(stage, recorder, "Shop.Shipping", "Pin to top", () => explorer.HasPinnedProjects);
            await recorder.Hold(1);

            recorder.Beat("Focus on it and its references leaves out the rest. Those projects stay loaded.",
                "When only a few of them matter, choose Focus on it and its references. The rest leave the tree, but they stay loaded, and they still build.");
            await ShopTreeMenuAsync(stage, recorder, "Shop.App", "Focus on it and its references", () => explorer.IsProjectViewNarrowed);
            await recorder.Hold(1.4);

            recorder.Beat("Tick the projects to show in the list, or choose Show all to bring them all back.",
                "This button lists every project. Tick the ones to show, or choose Show all to bring them all back.");
            var list = recorder.Named<ToggleButton>("Choose the projects shown");
            recorder.Focus(GuideExplorerArea(stage, pane) with { Width = 760, Height = 480 });
            await recorder.Click(list, () => { explorer.IsProjectListOpen = true; GuidePump(500); }, 0.8);
            var rows = recorder.Named<ListBox>("Projects shown in Solution Explorer");
            var billing = explorer.ProjectRows.First(project => project.Name == "Shop.Billing");
            await recorder.Click(Descendants<CheckBox>(GuideContainer(rows, billing)).First(), () => { billing.IsShown = true; GuidePump(400); }, 1);
            var all = recorder.Find<Button>(button => button.Content as string == "Show all" && button.Command == explorer.ShowAllProjectsCommand && ShopIsInPopup(button));
            await recorder.Click(all, () => { explorer.ShowAllProjectsCommand.Execute(null); GuidePump(400); }, 0.8);
            explorer.IsProjectListOpen = false;
            GuidePump(500);
            await recorder.Hold(0.6);

            var branches = shell.BranchStatus;
            recorder.Beat("The status bar shows your branch. Click it to switch, or type a name to create one.",
                "The status bar also shows your branch. Click it to switch to another one. Or type a new name, and choose Create and switch.");
            var branch = recorder.Named<Button>("Git branch");
            recorder.Focus(new Rect(0, 640, 440, 240));
            await recorder.Click(branch, () =>
            {
                shell.ShowBranchStatusCommand.Execute(null);
                GuidePumpUntil(() => ShopIsReady(branches) && branches.Branches.Count > 2, 30, () => "the branches");
                recorder.Focus(40, recorder.Find<BranchStatusView>(), branch);
            }, 2);
            await recorder.Type(recorder.Named<TextBox>("Find or name a branch"), "gift-notes");
            await recorder.Hold(0.6);
            await recorder.Click(recorder.Find<Button>(button => button.Command == branches.CreateBranchCommand), () =>
            {
                branches.CreateBranchCommand.Execute(null);
                GuidePumpUntil(() => branches.Branch == "gift-notes" && ShopIsReady(branches), 30, () => "the new branch");
                GuidePump(600);
            }, 1.2);

            recorder.Beat("Stashes put changes aside. Worktrees keep a second branch open in its own folder.",
                "Next to the branches are your stashes, for changes you put aside, and your worktrees, which keep a second branch open in a folder of its own.");
            if (!branches.IsOpen) { branches.IsOpen = true; await GuideWaitAsync(() => ShopIsReady(branches), "the branches"); }
            recorder.Focus(40, recorder.Find<BranchStatusView>(), branch);
            await recorder.Click(recorder.Named<RadioButton>("Stashes"), () => { branches.IsStashes = true; GuidePump(500); }, 1.6);
            await recorder.Click(recorder.Named<RadioButton>("Worktrees"), () => { branches.IsWorktrees = true; GuidePumpUntil(() => ShopIsReady(branches), 20, () => "the worktrees"); GuidePump(900); }, 1.8);
            branches.IsOpen = false;
            GuidePump(500);

            recorder.Beat("Settings are grouped and searchable. Type sticky scroll and press Enter.",
                "Settings have groups now, and a search. Type sticky scroll, press Enter, and you are there.");
            shell.OpenSettingsCommand.Execute(null);
            await GuideWaitAsync(() => recorder.FindAll<SettingsView>().Any(view => view.IsVisible), "Settings");
            GuideAgentsHideProfilePaths(stage);
            var settings = recorder.Find<SettingsView>(view => view.IsVisible);
            recorder.Focus(settings, 20);
            await recorder.Hold(1, "click");
            var search = GuideRecorder.Named<TextBox>(settings, "Search settings");
            await recorder.Type(search, "sticky scroll");
            await recorder.Hold(0.6);
            settings.Search.OpenCommand.Execute(null);
            GuidePump(700);
            await recorder.Hold(1.6, "click");
            settings.Search.Query = "";
            shell.CloseSettingsCommand.Execute(null);
            GuidePump(500);

            recorder.Beat("Tools › Agents holds everything for coding agents, and says what each item is for.",
                "Everything for coding agents now has a menu of its own, under Tools, Agents, and each item says what it is for.");
            await ShopAgentsMenuAsync(recorder);

            await ShopDesignerAsync(stage, recorder, folder);
            await ShopShowcaseAsync(stage, recorder, folder);

            recorder.Beat("Help › Check for updates… brings you this version.",
                "To get all of this, open the Help menu and choose Check for updates. Then try it on a solution of your own.");
            var help = recorder.Find<MenuItem>(item => item.Header as string == "_Help");
            recorder.Focus(help, 60);
            await recorder.Click(help, 0.6);
            var update = recorder.Find<MenuItem>(item => item.Command == shell.CheckForUpdatesCommand);
            recorder.Focus(40, help, update);
            await recorder.PointAt(update, 2);
            help.IsSubmenuOpen = false;
            GuidePump(400);
        }
        finally
        {
            await GuideCloseTabsAsync(stage);
            await shell.CloseWorkspaceAsync();
            GuideRemoveRepository(folder);
        }
    }

    private static async Task ShopAgentsMenuAsync(GuideRecorder recorder)
    {
        var tools = recorder.Find<MenuItem>(item => item.Header as string == "_Tools");
        recorder.Focus(tools, 60);
        await recorder.Click(tools, 0.5);
        var agents = recorder.Find<MenuItem>(item => item.Header as string == "_Agents");
        recorder.Focus(30, tools, agents);
        await recorder.Click(agents, () => { agents.IsSubmenuOpen = true; GuidePump(400); }, 0.4);
        var items = recorder.FindAll<MenuItem>(item => ItemsControl.ItemsControlFromItemContainer(item) == agents).Cast<FrameworkElement>().ToArray();
        recorder.Focus(30, [tools, .. items]);
        await recorder.Hold(1.2);
        await recorder.PointAt(items.First(item => ((MenuItem)item).Header as string == "Permissions…"), 1.4);
        agents.IsSubmenuOpen = false;
        tools.IsSubmenuOpen = false;
        ShopLeaveMenu(recorder);
    }

    private static async Task ShopDesignerAsync(GuideStage stage, GuideRecorder recorder, string folder)
    {
        var shell = stage.Shell;
        var designer = shell.Designer;
        bool Drawn() => designer.IsCurrent && !designer.IsBusy && !designer.ShowCanvasNotice;
        await shell.OpenDocumentAsync(Path.Combine(folder, "src", "Shop.App", "OrdersView.xaml"));
        await Idle();
        var document = shell.ActiveDocument!;
        await document.RefreshAnalysisAsync();
        XamlTuckPanes(stage);
        shell.ToggleSplitCommand.Execute(null);
        // Room for the sample data panel, which opens under its button, over the right of the preview.
        document.Split!.SetRatio(0.43);
        await GuideWaitAsync(() => document.Split is { HasLiveDesigner: true } && Drawn(), "the preview", 120);
        designer.SelectedNode = null;
        await Task.Delay(2500);

        recorder.Beat("Sample data above a XAML preview shows the view empty, full, loading or failed.",
            "On to the designer. Choose Sample data above a preview, and see your view with nothing in it, with a hundred items, while it loads, or when something went wrong.");
        var preview = new Rect(610, 160, 990, 580);
        await recorder.Hold(1, "click");
        var sample = designer.SampleData;
        var button = recorder.Named<ToggleButton>("Sample data");
        recorder.Focus(preview);
        await recorder.Click(button, () => { button.IsChecked = true; GuidePump(700); }, 0.7);
        foreach (var name in new[] { "Empty", "Many items", "Loading", "Error" })
        {
            var state = sample.States.First(state => state.Name == name);
            await recorder.Click(recorder.Named<RadioButton>(name), () =>
            {
                var before = designer.Image;
                state.IsSelected = true;
                GuidePumpUntil(() => !ReferenceEquals(designer.Image, before) && Drawn(), 60, () => name);
                designer.SelectedNode = null;
                GuidePump(300);
            }, 1.2);
        }
        await recorder.Click(button, () => { button.IsChecked = false; GuidePump(700); }, 1.4);

        recorder.Beat("Write your own values. Keep these values saves them with the project, for every preview.",
            "You can write your own values too, such as the names of customers. Keep these values saves them with the project, so that every preview uses them.");
        recorder.Focus(preview);
        await recorder.Click(button, () => { button.IsChecked = true; GuidePump(700); }, 0.4);
        await recorder.Click(recorder.Named<RadioButton>("Typical"), () =>
        {
            var before = designer.Image;
            sample.States[0].IsSelected = true;
            GuidePumpUntil(() => !ReferenceEquals(designer.Image, before) && Drawn(), 60, () => "typical data");
            GuidePump(300);
        }, 0.4);
        var customers = recorder.Named<TextBox>("OrderRow.Customer");
        await recorder.Type(customers, "Harbor Coffee | Lindqvist Books | Mori Cycles", perFrame: 5);
        var shown = designer.Image;
        sample.Members.First(member => member.Key == "OrderRow.Customer").CommitCommand.Execute(null);
        await GuideWaitAsync(() => !ReferenceEquals(designer.Image, shown) && Drawn(), "the customers");
        designer.SelectedNode = null;
        await recorder.Hold(1);
        var keep = recorder.Find<Button>(button => button.Content as string == "Keep these values");
        await recorder.Click(keep, () =>
        {
            sample.KeepValuesCommand.Execute(null);
            GuidePumpUntil(() => sample.FilePath is not null, 60, () => "the values file");
            // The new file is a change to the project, which draws the view again.
            GuidePump(2500);
            GuidePumpUntil(Drawn, 60, () => "the view with the kept values");
            designer.SelectedNode = null;
            GuidePump(300);
        }, 0.8);
        await recorder.Click(button, () => { button.IsChecked = false; GuidePump(700); }, 1.2);
    }

    private static async Task ShopShowcaseAsync(GuideStage stage, GuideRecorder recorder, string folder)
    {
        var shell = stage.Shell;
        recorder.Beat("WPF › Open view in its own window lets you use the view as your users would.",
            "Now open the view in its own window, from the WPF menu. There you can use it as your users would, and save or copy a picture of it.");
        var before = Application.Current.Windows.OfType<ShowcaseWindow>().ToHashSet();
        await XamlMenuAsync(recorder, "Open view in its own window", () => Application.Current.Windows.OfType<ShowcaseWindow>().Any(window => !before.Contains(window)));
        ShopLeaveMenu(recorder);
        var window = Application.Current.Windows.OfType<ShowcaseWindow>().First(window => !before.Contains(window));
        try
        {
            var showcase = (ShowcaseViewModel)window.DataContext;
            // The voice is written to files; only playing the video in the window would be heard while recording.
            Descendants<MediaElement>(window).First().IsMuted = true;
            // A test cannot host the live view, whose picture the recorder draws in its place, and the pane would say so.
            foreach (var note in Descendants<NativePreviewPane>(window).SelectMany(pane => pane.Children.OfType<TextBlock>())) note.Opacity = 0;
            await recorder.BringAsync(window, new Point(190, 76));
            await recorder.Until(() => showcase.IsLive && !showcase.IsBusy, "the view in its window", 120);
            await Task.Delay(800);
            await recorder.Hold(1.6);
            await recorder.PointAt(recorder.Find<Button>(button => button.Command == showcase.SavePictureCommand), 1);

            recorder.Beat("Draft the steps gives you a script: what each step does, and what is said meanwhile.",
                "Next, show how it is used. Draft the steps writes a first script: what each step does in the view, and what is said meanwhile. Put it into your own words.");
            var draft = recorder.Find<Button>(button => button.Command == showcase.DraftStepsCommand);
            await recorder.Click(draft, () => { showcase.DraftStepsCommand.Execute(null); GuidePumpUntil(() => showcase.Steps.Count > 2, 60, () => "the steps"); GuidePump(400); }, 1);
            var narration = Descendants<TextBox>(window).First(box => box.IsVisible && ReferenceEquals(box.DataContext, showcase.Steps[0]) && XamlName(box) == "Narration");
            await recorder.Type(narration, "These are the orders of the day.", perFrame: 4);
            await recorder.Hold(0.8);

            recorder.Beat("Make the video plays the steps in the view and reads your text aloud.",
                "Then choose Make the video. WpfStudio plays the steps in the view, reads your text aloud, and adds captions.");
            var make = recorder.Find<Button>(button => button.Command == showcase.MakeVideoCommand);
            await recorder.Click(make, () => { showcase.MakeVideoCommand.Execute(null); GuidePump(500); }, 0.5);
            await recorder.Until(() => !showcase.IsMakingVideo, "the video", 240);
            if (!showcase.HasVideo || showcase.Steps.Any(step => step.Problem is not null)) throw new InvalidOperationException("The video was not made as it should: " + showcase.Status + string.Concat(showcase.Steps.Select(step => " " + step.Problem)));
            await Task.Delay(1500);
            await recorder.Hold(1);

            recorder.Beat("The video is kept in docs/controls, with pictures and a page about the control.",
                "The video is kept with your project, in the docs controls folder. Beside it are a picture of each step, and a page about the control.");
            var play = GuideRecorder.Named<ToggleButton>(window, "Play");
            await recorder.Click(play, () => { GuideToggle(play); GuidePump(700); }, 0.3);
            for (var frame = 0; frame < 12; frame++)
            {
                await Task.Delay(500);
                await recorder.Hold(0.3, "wait");
            }

            recorder.Beat("Document with the agent has your coding agent write the steps and make the video.",
                "Or choose Document with the agent. Your coding agent tries the control, writes the steps and the words, and makes the video for you. You read its request before you send it.");
            var ask = recorder.Find<Button>(button => button.Command == showcase.AskAgentCommand);
            ask.BringIntoView();
            await Idle();
            recorder.Focus(ask, 260);
            await recorder.PointAt(ask, 2.4);
        }
        finally
        {
            await recorder.BringAsync(null);
            window.Close();
            await Idle();
        }
    }

    // ------------------------------------------------------------------ helpers

    private static bool ShopIsOpen(ShellViewModel shell, string path) => string.Equals(shell.Workspace?.Path, path, StringComparison.OrdinalIgnoreCase) && shell.Explorer.Nodes.Count > 0;

    private static bool ShopIsReady(BranchStatusViewModel branches) => !branches.IsLoading && !branches.Git.IsBusy;

    private static bool ShopIsInPopup(DependencyObject element) => PresentationSource.FromDependencyObject(element)?.RootVisual.GetType().Name == "PopupRoot";

    private static void GuideToggle(ToggleButton button)
    {
        button.IsChecked = button.IsChecked != true;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    }

    /// <summary>Takes the mark off the menu bar, which the mouse leaving a closed menu would do.</summary>
    private static void ShopLeaveMenu(GuideRecorder recorder)
    {
        var marked = typeof(MenuItem).GetProperty(nameof(MenuItem.IsHighlighted))!;
        foreach (var item in recorder.FindAll<MenuItem>(item => item.Role is MenuItemRole.TopLevelHeader && item.IsHighlighted)) marked.SetValue(item, false);
        GuidePump(400);
    }

    /// <summary>Keeps the real mouse from the pop-ups and the second window too: resting where a menu opens, it would mark an item and open its tool tip.</summary>
    private static IDisposable ShopNoMouse()
    {
        static void Ignore(object sender, PreProcessInputEventArgs args)
        {
            if (args.StagingItem.Input.Device is MouseDevice) args.Cancel();
        }
        InputManager.Current.PreProcessInput += Ignore;
        return new GuideUndo(() => InputManager.Current.PreProcessInput -= Ignore);
    }

    /// <summary>Keeps the window's pop-ups open until a step closes them: a recording need not be the active window, and they close with that.</summary>
    private static IDisposable ShopKeepPopupsOpen(GuideStage stage)
    {
        var popups = Descendants<Popup>(stage.Window).Where(popup => !popup.StaysOpen).ToArray();
        foreach (var popup in popups) popup.StaysOpen = true;
        return new GuideUndo(() => { foreach (var popup in popups) popup.StaysOpen = false; });
    }

    /// <summary>Right-clicks a project in the tree and chooses an item of its menu.</summary>
    private static async Task ShopTreeMenuAsync(GuideStage stage, GuideRecorder recorder, string project, string choice, Func<bool> done)
    {
        var item = GuideExplorerItem(recorder, project);
        var tree = GuideAncestor<TreeView>(item);
        var header = GuideHeader(item);
        var menu = tree.ContextMenu!;
        var area = GuideExplorerArea(stage, recorder.Find<SolutionExplorerPane>()) with { Width = 760, Height = 480 };
        recorder.Focus((Rect?)null);
        await recorder.Click(header, () =>
        {
            ((ExplorerNode)item.DataContext).IsSelected = true;
            var at = header.TranslatePoint(new Point(header.ActualWidth / 2, header.ActualHeight / 2), tree);
            menu.PlacementTarget = tree;
            menu.Placement = PlacementMode.Relative;
            (menu.HorizontalOffset, menu.VerticalOffset) = (at.X, at.Y);
            menu.IsOpen = true;
            GuidePump(200);
            // As at the edge of a screen, the menu moves up until it fits.
            var bottom = GuidePopupArea(stage, menu).Bottom;
            if (bottom > GuideRecorder.Height - 12) menu.VerticalOffset -= bottom - (GuideRecorder.Height - 12);
            GuidePump(300);
        }, 0.6);
        var entry = recorder.Find<MenuItem>(entry => entry.Header as string == choice && ItemsControl.ItemsControlFromItemContainer(entry) == menu);
        await recorder.Click(entry, () =>
        {
            GuideInvoke(entry, wait: 0);
            menu.IsOpen = false;
            GuidePumpUntil(done, 10, () => choice);
            GuidePump(500);
            recorder.Focus(area);
        }, 0.8);
    }

    // ---- The practice shop

    /// <summary>
    /// Off camera: writes the shop, builds it, gives it a history with branches, a stash and a worktree, and opens both of its solutions
    /// once, so that they are recent. Leaves the shell on the Start page and returns the shop's folder.
    /// </summary>
    private static async Task<string> ShopAsync(GuideStage stage)
    {
        var shell = stage.Shell;
        var folder = Path.Combine(stage.Practice, "Shop");
        if (Directory.Exists(folder)) { GuideRemoveRepository(folder); Directory.Delete(folder, recursive: true); }
        var worktree = folder + " hotfix";
        if (Directory.Exists(worktree)) Directory.Delete(worktree, recursive: true);
        foreach (var (name, text) in ShopFiles())
        {
            var path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, text);
        }
        await GuideGitAsync(stage, folder, "init", "-b", "main");
        await GuideGitAsync(stage, folder, "add", ".");
        await GuideGitAsync(stage, folder, "commit", "-m", "Shop");
        foreach (var branch in new[] { "faster-search", "fix-prices", "new-invoice" }) await GuideGitAsync(stage, folder, "branch", branch);
        await GuideGitAsync(stage, folder, "worktree", "add", worktree, "fix-prices");
        await File.AppendAllTextAsync(Path.Combine(folder, "src", "Shop.Reports", "Reports.cs"), "\n// Totals by month, to finish later.\n");
        await GuideGitAsync(stage, folder, "stash", "push", "-m", "Totals by month, half done");

        var (shop, tools) = (Path.Combine(folder, "Shop.sln"), Path.Combine(folder, "ShopTools.sln"));
        foreach (var (solution, operation) in new[] { (shop, BuildOperation.Restore), (shop, BuildOperation.Build), (tools, BuildOperation.Restore) })
        {
            var built = await new BuildService().RunAsync(new(solution, operation));
            if (built.ExitCode != 0) throw new InvalidOperationException($"{Path.GetFileName(solution)}: {operation} failed.");
        }
        foreach (var solution in new[] { tools, shop })
        {
            await LoadSettledWorkspaceAsync(shell, solution);
            await GuideCloseTabsAsync(stage);
            await Task.Delay(1500);
            await shell.Session.SaveNowAsync();
        }
        await shell.WindowLayouts.ApplyCommand.ExecuteAsync("Default");
        await Idle();
        GuideTool(stage, "Explorer").IsSelected = true;
        GuideTool(stage, "WpfTools").IsSelected = true;
        GuideTool(stage, "Output").IsSelected = true;
        if (!await shell.CloseWorkspaceAsync()) throw new InvalidOperationException("The shop did not close: " + shell.Status);
        foreach (var path in shell.RecentWorkspaces.Where(path => !path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)).ToArray()) shell.RecentWorkspaces.Remove(path);
        shell.OutputLogs.ClearCommand.Execute(null);
        shell.Status = "Ready";
        await Idle();
        return folder;
    }

    private static IEnumerable<(string Name, string Text)> ShopFiles()
    {
        yield return (".gitignore", "bin/\nobj/\n");
        yield return ("Shop.sln", ShopSolution("Shop.Shipping", "Shop.App", "Shop.Reports", "Shop.Core", "Shop.Customers", "Shop.Billing", "Shop.Catalog"));
        yield return ("ShopTools.sln", ShopSolution("Shop.Import", "Shop.Core"));
        yield return ("ShopLabels.sln", ShopSolution("Shop.Shipping", "Shop.Core"));
        foreach (var (name, references, file, text) in new (string, string[], string, string)[]
                 {
                     ("Shop.Core", [], "Money.cs", "namespace Shop.Core;\n\npublic readonly record struct Money(decimal Amount, string Currency);\n"),
                     ("Shop.Catalog", ["Shop.Core"], "Product.cs", "using Shop.Core;\n\nnamespace Shop.Catalog;\n\npublic sealed record Product(string Name, Money Price);\n"),
                     ("Shop.Shipping", ["Shop.Core"], "Delivery.cs", "using Shop.Core;\n\nnamespace Shop.Shipping;\n\npublic sealed record Delivery(string Name, int Days, Money Price);\n"),
                     ("Shop.Customers", ["Shop.Core"], "Customer.cs", "namespace Shop.Customers;\n\npublic sealed record Customer(string Name, string City);\n"),
                     ("Shop.Billing", ["Shop.Core", "Shop.Customers"], "Invoice.cs", "using Shop.Core;\nusing Shop.Customers;\n\nnamespace Shop.Billing;\n\npublic sealed record Invoice(Customer Customer, Money Total);\n"),
                     ("Shop.Reports", ["Shop.Billing"], "Reports.cs", "using Shop.Billing;\n\nnamespace Shop.Reports;\n\npublic static class Reports\n{\n    public static decimal Total(IEnumerable<Invoice> invoices) => invoices.Sum(invoice => invoice.Total.Amount);\n}\n"),
                     ("Shop.Import", ["Shop.Core"], "PriceList.cs", "using Shop.Core;\n\nnamespace Shop.Import;\n\npublic static class PriceList\n{\n    public static Money Read(string line) => new(decimal.Parse(line), \"EUR\");\n}\n"),
                 })
        {
            yield return ($"src/{name}/{name}.csproj", ShopProject("net10.0", "", references));
            yield return ($"src/{name}/{file}", text);
        }
        yield return ("src/Shop.App/Shop.App.csproj", ShopProject("net10.0-windows", "\n    <OutputType>WinExe</OutputType>\n    <UseWPF>true</UseWPF>", ["Shop.Catalog", "Shop.Shipping"]));
        yield return ("src/Shop.App/App.xaml", "<Application x:Class=\"Shop.App.App\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" StartupUri=\"MainWindow.xaml\" />\n");
        yield return ("src/Shop.App/App.xaml.cs", "using System.Windows;\n\nnamespace Shop.App;\n\npublic partial class App : Application;\n");
        yield return ("src/Shop.App/MainWindow.xaml", """
            <Window x:Class="Shop.App.MainWindow"
                    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    xmlns:local="clr-namespace:Shop.App"
                    Title="Shop" Width="760" Height="480">
              <local:OrdersView />
            </Window>

            """);
        yield return ("src/Shop.App/MainWindow.xaml.cs", "using System.Windows;\n\nnamespace Shop.App;\n\npublic partial class MainWindow : Window\n{\n    public MainWindow() => InitializeComponent();\n}\n");
        yield return ("src/Shop.App/OrdersView.xaml.cs", "using System.Windows.Controls;\n\nnamespace Shop.App;\n\npublic partial class OrdersView : UserControl\n{\n    public OrdersView() => InitializeComponent();\n}\n");
        yield return ("src/Shop.App/OrdersViewModel.cs", """
            using System.Collections.ObjectModel;

            namespace Shop.App;

            public interface IOrderService;

            public enum OrderStatus { New, Packed, Shipped }

            public sealed class OrderRow
            {
                public string Customer { get; set; } = "";
                public string City { get; set; } = "";
                public decimal Total { get; set; }
                public OrderStatus Status { get; set; }

                public override string ToString() => Customer;
            }

            /// <summary>The orders of today. It needs the shop's service, so a designer cannot make one.</summary>
            public sealed class OrdersViewModel(IOrderService service)
            {
                public IOrderService Service { get; } = service;
                public ObservableCollection<OrderRow> Orders { get; } = [];
                public bool IsLoading { get; set; }
                public bool HasError { get; set; }
                public string ErrorMessage { get; set; } = "";
            }

            """);
        yield return ("src/Shop.App/OrdersView.xaml", ShopOrdersView);
    }

    private static string ShopProject(string framework, string more, string[] references) =>
        $"""
        <Project Sdk="Microsoft.NET.Sdk">

          <PropertyGroup>
            <TargetFramework>{framework}</TargetFramework>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>{more}
          </PropertyGroup>
        {(references.Length == 0 ? "" : $"\n  <ItemGroup>{string.Concat(references.Select(name => $"\n    <ProjectReference Include=\"..\\{name}\\{name}.csproj\" />"))}\n  </ItemGroup>\n")}
        </Project>

        """;

    private static string ShopSolution(params string[] projects)
    {
        var text = new StringBuilder("\nMicrosoft Visual Studio Solution File, Format Version 12.00\n# Visual Studio Version 17\nVisualStudioVersion = 17.0.31903.59\nMinimumVisualStudioVersion = 10.0.40219.1\n");
        foreach (var name in projects)
            text.Append($"Project(\"{{9A19103F-16F7-4668-BE54-9A1E7A4F7556}}\") = \"{name}\", \"src\\{name}\\{name}.csproj\", \"{Id(name)}\"\nEndProject\n");
        text.Append("Global\n\tGlobalSection(SolutionConfigurationPlatforms) = preSolution\n\t\tDebug|Any CPU = Debug|Any CPU\n\t\tRelease|Any CPU = Release|Any CPU\n\tEndGlobalSection\n\tGlobalSection(ProjectConfigurationPlatforms) = postSolution\n");
        foreach (var name in projects)
            foreach (var configuration in new[] { "Debug", "Release" })
                foreach (var kind in new[] { "ActiveCfg", "Build.0" })
                    text.Append($"\t\t{Id(name)}.{configuration}|Any CPU.{kind} = {configuration}|Any CPU\n");
        return text.Append("\tEndGlobalSection\nEndGlobal\n").Replace("\n", "\r\n").ToString();

        static string Id(string name) => new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(name)).AsSpan(0, 16)).ToString("B").ToUpperInvariant();
    }

    private const string ShopOrdersView = """
        <UserControl x:Class="Shop.App.OrdersView"
                     xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                     xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                     xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
                     xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
                     xmlns:local="clr-namespace:Shop.App"
                     mc:Ignorable="d"
                     d:DataContext="{d:DesignInstance local:OrdersViewModel}"
                     d:DesignWidth="640" d:DesignHeight="430"
                     Background="#F5F6FA" Foreground="#20242E" FontFamily="Segoe UI" FontSize="14">
          <UserControl.Resources>
            <BooleanToVisibilityConverter x:Key="Shown" />
          </UserControl.Resources>
          <Grid Margin="24,20">
            <Grid.RowDefinitions>
              <RowDefinition Height="Auto" />
              <RowDefinition Height="Auto" />
              <RowDefinition Height="*" />
            </Grid.RowDefinitions>
            <Grid.ColumnDefinitions>
              <ColumnDefinition Width="*" />
              <ColumnDefinition Width="210" />
            </Grid.ColumnDefinitions>

            <StackPanel Orientation="Horizontal" Margin="0,0,0,14">
              <TextBlock Text="Orders today" FontSize="22" FontWeight="SemiBold" />
              <TextBlock Text="{Binding Orders.Count}" FontSize="22" Foreground="#5B6172" Margin="10,0,0,0" />
            </StackPanel>

            <!-- Something went wrong -->
            <Border Grid.Row="1" Background="#FDECEC" BorderBrush="#E5484D" BorderThickness="1" CornerRadius="6" Padding="12,8" Margin="0,0,16,12"
                    Visibility="{Binding HasError, Converter={StaticResource Shown}}">
              <TextBlock Text="{Binding ErrorMessage}" Foreground="#A4262C" TextWrapping="Wrap" />
            </Border>

            <ListBox x:Name="OrderList" Grid.Row="2" ItemsSource="{Binding Orders}" Background="Transparent" BorderThickness="0" Margin="0,0,16,0"
                     HorizontalContentAlignment="Stretch" ScrollViewer.HorizontalScrollBarVisibility="Disabled">
              <ListBox.ItemTemplate>
                <DataTemplate>
                  <Border Background="White" BorderBrush="#E1E4EC" BorderThickness="1" CornerRadius="8" Padding="14,9" Margin="0,2">
                    <DockPanel>
                      <StackPanel DockPanel.Dock="Left">
                        <TextBlock Text="{Binding Customer}" FontWeight="SemiBold" TextTrimming="CharacterEllipsis" />
                        <TextBlock Foreground="#5B6172" FontSize="12" TextTrimming="CharacterEllipsis"><Run Text="{Binding City}" /> · <Run Text="{Binding Status}" /></TextBlock>
                      </StackPanel>
                      <TextBlock Text="{Binding Total, StringFormat=C}" FontWeight="SemiBold" HorizontalAlignment="Right" VerticalAlignment="Center" />
                    </DockPanel>
                  </Border>
                </DataTemplate>
              </ListBox.ItemTemplate>
            </ListBox>

            <!-- Still loading -->
            <StackPanel Grid.Row="2" VerticalAlignment="Center" Margin="40,0,56,40" Visibility="{Binding IsLoading, Converter={StaticResource Shown}}">
              <TextBlock Text="Loading orders…" HorizontalAlignment="Center" Foreground="#5B6172" Margin="0,0,0,10" />
              <ProgressBar IsIndeterminate="True" Height="4" Foreground="#3E63DD" BorderThickness="0" Background="#DDE1EC" />
            </StackPanel>

            <!-- Nothing to show -->
            <TextBlock Grid.Row="2" Text="No orders yet. New ones show up here." HorizontalAlignment="Center" VerticalAlignment="Center" Margin="0,0,16,40">
              <TextBlock.Style>
                <Style TargetType="TextBlock">
                  <Setter Property="Visibility" Value="Collapsed" />
                  <Setter Property="Foreground" Value="#5B6172" />
                  <Style.Triggers>
                    <MultiDataTrigger>
                      <MultiDataTrigger.Conditions>
                        <Condition Binding="{Binding Orders.Count}" Value="0" />
                        <Condition Binding="{Binding IsLoading}" Value="False" />
                      </MultiDataTrigger.Conditions>
                      <Setter Property="Visibility" Value="Visible" />
                    </MultiDataTrigger>
                  </Style.Triggers>
                </Style>
              </TextBlock.Style>
            </TextBlock>

            <Border Grid.RowSpan="3" Grid.Column="1" Background="White" BorderBrush="#E1E4EC" BorderThickness="1" CornerRadius="8" Padding="16">
              <StackPanel>
                <TextBlock Text="Ship it with" FontWeight="SemiBold" Margin="0,0,0,8" />
                <ComboBox x:Name="Delivery" SelectedIndex="0" Padding="8,5">
                  <ComboBoxItem Content="Standard" />
                  <ComboBoxItem Content="Express" />
                  <ComboBoxItem Content="Pick up in store" />
                </ComboBox>
                <CheckBox x:Name="GiftWrap" Content="Gift wrap" Margin="0,16,0,0" />
                <StackPanel Margin="0,10,0,0" Visibility="{Binding IsChecked, ElementName=GiftWrap, Converter={StaticResource Shown}}">
                  <TextBlock Text="Gift note" Foreground="#5B6172" FontSize="12" Margin="0,0,0,4" />
                  <TextBox x:Name="GiftNote" Padding="6,5" />
                </StackPanel>
                <Button x:Name="Ship" Content="Ship order" Padding="0,8" Margin="0,18,0,0" Background="#3E63DD" Foreground="White" BorderThickness="0">
                  <Button.Triggers>
                    <EventTrigger RoutedEvent="Button.Click">
                      <BeginStoryboard>
                        <Storyboard>
                          <DoubleAnimation Storyboard.TargetName="Shipped" Storyboard.TargetProperty="Opacity" To="1" Duration="0:0:0.3" />
                        </Storyboard>
                      </BeginStoryboard>
                    </EventTrigger>
                  </Button.Triggers>
                </Button>
                <TextBlock x:Name="Shipped" Text="On its way!" Foreground="#2B8A3E" FontWeight="SemiBold" HorizontalAlignment="Center" Margin="0,12,0,0" Opacity="0" />
              </StackPanel>
            </Border>
          </Grid>
        </UserControl>

        """;
}
