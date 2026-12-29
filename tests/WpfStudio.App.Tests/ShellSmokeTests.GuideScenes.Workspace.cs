using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using AvalonDock;
using AvalonDock.Controls;
using AvalonDock.Layout;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.Git;
using WpfStudio.App.Features.WindowLayouts;
using WpfStudio.App.ViewModels;
using WpfStudio.App.Views;
using WpfStudio.App.Views.Shell;

namespace WpfStudio.App.Tests;

/// <summary>The user guide's Workspace scenes about getting around: opening, jumping, bookmarks, tabs and layouts.</summary>
public sealed partial class ShellSmokeTests
{
    private static Dictionary<string, Func<GuideStage, GuideRecorder, Task>> WorkspaceGuideScenes() => new()
    {
        ["start"] = RecordStartAsync,
        ["navigation"] = RecordNavigationAsync,
        ["bookmarks"] = RecordBookmarksAsync,
        ["sessions"] = RecordSessionsAsync,
        ["layouts"] = RecordLayoutsAsync,
    };

    private static async Task RecordStartAsync(GuideStage stage, GuideRecorder recorder)
    {
        var shell = stage.Shell;
        var project = await GuideWorkAsync(stage);
        await shell.Session.ForgetSavedTabsCommand.ExecuteAsync(null);
        if (!await shell.CloseWorkspaceAsync()) throw new InvalidOperationException("The practice project did not close: " + shell.Status);
        GuideOwnRecents(stage);
        shell.Status = "Ready";
        await Idle();

        recorder.Beat("Open a project and find a command",
            "Open a project, and find your way around it. One search box, in the title bar, finds files, code and commands.");
        await recorder.Hold(2);

        recorder.Beat("On the Start page, choose Open solution or project, and pick CounterApp.csproj.",
            "On the Start page, choose Open solution or project, and pick the practice project, Counter App dot C S proj. Projects you opened before wait under Recent.");
        var open = recorder.Named<Button>("Open solution or project");
        recorder.Focus(60, open, recorder.Find<TextBlock>(text => text.Text == "RECENT"));
        await recorder.Hold(0.8);
        stage.Dialogs.Files.Enqueue(project);
        await recorder.Click(open);
        recorder.Focus((Rect?)null);
        await recorder.Until(() => shell.Workspace is not null && !shell.IsBusy && !shell.IsProjectModelRefreshing && shell.Explorer.Nodes.Count > 0, "the project", 120);
        await shell.Session.Restoring;
        await Task.Delay(2500);
        await recorder.Hold(1);

        recorder.Beat("Expand the project in Solution Explorer for its files. WPF Explorer lists its views and assets.",
            "In Solution Explorer, on the left, expand the project to see its files. WPF Explorer, on the right, has already found what WPF projects are made of: views, view models, resources and pictures.");
        var explorer = recorder.Find<SolutionExplorerPane>();
        recorder.Focus(explorer, 16);
        var root = GuideExplorerItem(recorder, "CounterApp");
        await recorder.Click(Descendants<ToggleButton>(root).First(), () => { root.IsExpanded = true; GuideHideOutside(stage); GuidePump(500); }, 1.4);
        recorder.Focus(recorder.Find<WpfExplorerPane>(), 16);
        await recorder.Hold(1.6);

        recorder.Beat("Double-click MainWindow.xaml to open it.", "Double-click MainWindow dot zammel to open it.");
        var view = GuideExplorerItem(recorder, "MainWindow.xaml");
        recorder.Focus(explorer, 16);
        await recorder.DoubleClick(GuideHeader(view), () =>
        {
            shell.OpenNodeCommand.Execute(view.DataContext);
            GuidePumpUntil(() => shell.ActiveDocument is not null, 30, () => "MainWindow.xaml");
            recorder.Focus((Rect?)null);
        });
        await recorder.Hold(1);

        recorder.Beat("Press Ctrl+P, or click the search box, and type a few letters of a file's name.",
            "Press Control, P, or click the search box, and type a few letters of a file's name. They don't have to be next to each other: w, s, t finds Warehouse Stock. Press Enter to open it.");
        var box = recorder.Find<Button>(button => button.Command == shell.QuickOpenCommand && GuideAncestorOrNull<ShellTitleBar>(button) is not null && button.ActualWidth > 200);
        await recorder.Click(box, 0.6);
        await GuidePaletteTypeAsync(stage, recorder, "wst", "Warehouse.Stock.cs", 1.4);
        await GuidePaletteChooseAsync(stage, recorder, "Warehouse.Stock.cs", () => shell.ActiveDocument?.FileName == "Warehouse.Stock.cs", code: true);

        recorder.Beat("Add a colon and a number to open the file at that line: orderdesk.cs:10.",
            "Add a colon and a number, and the file opens at that line. That helps with a line number from a log or a colleague.");
        await GuidePaletteOpenAsync(recorder, shell.QuickOpenCommand);
        await GuidePaletteTypeAsync(stage, recorder, "orderdesk.cs:10", "OrderDesk.cs", 1.2);
        await GuidePaletteChooseAsync(stage, recorder, "OrderDesk.cs", () => shell.ActiveDocument?.FileName == "OrderDesk.cs", code: true);

        recorder.Beat("Start with # to find a type or a member anywhere in the project.",
            "Start with a hash sign to find a type or a member anywhere in the project. Type ship, and choose the Ship method.");
        await GuidePaletteOpenAsync(recorder, shell.QuickOpenCommand);
        await GuidePaletteTypeAsync(stage, recorder, "#ship", "Ship", 1.2, exact: false);
        await GuidePaletteChooseAsync(stage, recorder, "Ship", () => shell.ActiveDocument?.FileName == "Warehouse.cs", exact: false, code: true);

        recorder.Beat("Press Ctrl+Shift+P for every command, each with its menu and its shortcut.",
            "Press Control, Shift, P for every command in WpfStudio. Each one shows the menu it is in, and its shortcut, so you can learn them as you go.");
        await GuidePaletteOpenAsync(recorder, shell.CommandPaletteCommand);
        await GuideWaitAsync(() => shell.Palette.Results.Count > 50, "the commands");
        recorder.Focus(GuidePaletteArea(stage, recorder));
        await recorder.Hold(2);

        recorder.Beat("Type metrics, and choose Code metrics…", "Type metrics, and choose Code metrics. Its form opens, ready to measure this project.");
        await GuidePaletteTypeAsync(stage, recorder, "> metrics", "Code metrics…", 1);
        await GuidePaletteChooseAsync(stage, recorder, "Code metrics…", () => shell.CodeMetrics.IsOpen, weight: 2.4);

        recorder.Beat("Ctrl+E lists the files you used last. Press Enter to go back to the one before.",
            "Close it, and press Control, E for the files you used last, the newest first. The one you were in before this is on top, so Enter takes you back to it.");
        var form = shell.CodeMetrics;
        var close = recorder.Find<Button>(button => button.Command == form.CloseCommand && button.IsVisible);
        await recorder.Click(close, () => { form.CloseCommand.Execute(null); GuidePumpUntil(() => !form.IsOpen, 10, () => "Code metrics to close"); }, 0.4);
        await GuidePaletteOpenAsync(recorder, shell.ShowRecentFilesCommand);
        recorder.Focus(GuidePaletteArea(stage, recorder));
        await recorder.Hold(1.6);
        await GuidePaletteChooseAsync(stage, recorder, "OrderDesk.cs", () => shell.ActiveDocument?.FileName == "OrderDesk.cs", weight: 1.6);
    }

    private static async Task RecordNavigationAsync(GuideStage stage, GuideRecorder recorder)
    {
        var shell = stage.Shell;
        await GuideWorkAsync(stage);
        XamlTuckPanes(stage);
        var (document, editor) = await GuideCodeAsync(stage, "Warehouse.cs");
        GuideCaret(editor, "reserved[product] = Reserved(product) + quantity", 0);
        editor.ScrollToHome();
        await Idle();

        recorder.Beat("Jump to a method", "Jump to a method. You don't have to scroll to find one: lists and shortcuts take you there, and bring you back.");
        await recorder.Hold(2);

        recorder.Beat("The bar above the code names the type and the member the caret is in.",
            "The bar above the code says where the caret is: in the Warehouse class, in its Reserve method.");
        var bar = recorder.Find<EditorNavigationBar>();
        var members = Descendants<Button>(bar).First(button => button.IsVisible && (button.ToolTip as string)?.StartsWith("Members of this type", StringComparison.Ordinal) == true);
        GuideFocus(recorder, 24, GuideArea(stage, bar, 860), XamlLines(stage, editor, 3, 24));
        await recorder.PointAt(members, 1.6);

        recorder.Beat("Choose Code › File structure…, Alt+\\, for everything the file declares, in order.",
            "Choose Code, then File structure, or press Alt, backslash. The list has everything this file declares, in order, with types and parameters, and opens on the member you are in.");
        await GuideMenuPathAsync(recorder, "_Code", "File structure…");
        await GuideWaitAsync(() => shell.Palette.IsOpen && shell.Palette.Results.Count > 3, "the file's structure");
        recorder.Focus(GuidePaletteArea(stage, recorder));
        await recorder.Hold(2);

        recorder.Beat("Type part of a name after the @, then press Enter: ship jumps to Ship.", "Type part of a name after the at sign, and press Enter. Ship is the first match, so the caret goes there.");
        await GuidePaletteTypeAsync(stage, recorder, "@ship", "Ship", 1, exact: false);
        await GuidePaletteChooseAsync(stage, recorder, "Ship", () => !shell.Palette.IsOpen, exact: false, weight: 1.6, code: true);

        recorder.Beat("Alt+M lists the members of this type. Those in its other file are dimmed.",
            "Press Alt, M, or click the member's name, for the members of this type alone. Warehouse is a partial class, and the members its other file declares are here too, dimmed.");
        recorder.Focus(GuideCodeView(stage));
        // The list closes when the real mouse is pressed elsewhere; a recording keeps it open until it is chosen from.
        var popup = GuideField<Popup>(bar, "_list");
        popup.StaysOpen = true;
        List<string> Listed() => GuideField<ListBox>(bar, "_choices").Items.OfType<ListBoxItem>().Select(item => (item.Tag as NavigationChoice)?.Text ?? "").ToList();
        await recorder.Click(members, () =>
        {
            members.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            GuidePumpUntil(() => Listed().Any(text => text.StartsWith("Available", StringComparison.Ordinal)), 20, () => $"the members of the other file; open: {popup.IsOpen}, listed: {string.Join(", ", Listed())}");
        }, 0.3);
        var list = GuideAncestor<ListBox>(recorder.FindAll<ListBoxItem>(item => item.Tag is NavigationChoice).First());
        GuideFocus(recorder, 30, GuideArea(stage, bar, 700), GuidePopupArea(stage, list));
        await recorder.Hold(2);

        recorder.Beat("A–Z sorts them by name. Choose Available, and its file opens there.",
            "A to Z sorts them by name. Choose Available, and Warehouse dot Stock dot C S opens at that method.");
        var sort = recorder.Find<ToggleButton>(toggle => toggle.Content as string == "A–Z");
        GuideFocus(recorder, 30, GuideArea(stage, bar, 700), GuidePopupArea(stage, list));
        await recorder.Click(sort, () =>
        {
            sort.IsChecked = true;
            sort.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            GuidePump(1200);
        }, 1);
        var available = recorder.Find<ListBoxItem>(item => item.Tag is NavigationChoice { Text: var text } && text.StartsWith("Available", StringComparison.Ordinal));
        var choice = (NavigationChoice)available.Tag;
        await recorder.Click(available, () =>
        {
            typeof(EditorNavigationBar).GetMethod("Choose", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(bar, [choice]);
            popup.StaysOpen = false;
            GuidePumpUntil(() => shell.ActiveDocument?.FileName == "Warehouse.Stock.cs", 20, () => "the other file");
            GuidePump(900);
            recorder.Focus(GuideCodeView(stage));
        }, 1.6);

        recorder.Beat("Choose Code › Navigate back, Ctrl+-, to return to where you were.",
            "To return, choose Code, then Navigate back, or press Control, minus. Each jump is remembered, so you can go back more than once.");
        await GuideMenuPathAsync(recorder, "_Code", "Navigate back");
        await GuideWaitAsync(() => shell.ActiveDocument?.FileName == "Warehouse.cs", "the way back");
        await Task.Delay(600);
        recorder.Focus(GuideCodeView(stage));
        await recorder.Hold(1.4);

        recorder.Beat("With the caret on a call, F12 goes to what it calls.",
            "With the caret on a call, press F12 to go to its definition. Here, from the call to Release, up to the method itself.");
        editor = GuideToolsEditor(stage);
        var call = editor.Text.IndexOf("Release(product, quantity);", StringComparison.Ordinal);
        editor.ScrollToLine(editor.Document.GetLineByOffset(call).LineNumber);
        await Idle();
        recorder.Focus(GuideCodeView(stage));
        using (var mark = XamlMark(editor, call, "Release".Length))
            await recorder.Click(mark.Span, () => editor.Select(call, 0), 0.8);
        shell.GoToDefinitionCommand.Execute(null);
        await GuideWaitAsync(() => editor.CaretOffset < call, "the definition");
        recorder.Focus(GuideCodeView(stage));
        await recorder.Hold(1.6, "click");

        recorder.Beat("Alt+F12 peeks instead: the definition opens in a card, and you stay in place.",
            "Or press Alt, F12 to peek. The definition of Available opens in a card under the line, even though it is in another file. Escape closes it.");
        var use = editor.Text.IndexOf("Available(product) < quantity", StringComparison.Ordinal);
        editor.ScrollToLine(editor.Document.GetLineByOffset(use).LineNumber);
        await Idle();
        recorder.Focus(GuideCodeView(stage));
        using (var mark = XamlMark(editor, use, "Available".Length))
            await recorder.Click(mark.Span, () => editor.Select(use, 0), 0.5);
        await shell.PeekDefinitionCommand.ExecuteAsync(null);
        await GuideWaitAsync(() => shell.ActiveDocument?.Peek is { Text.Length: > 0 }, "the definition to peek at");
        await Task.Delay(800);
        recorder.Focus(GuideCodeView(stage));
        await recorder.Hold(2.4, "click");
        shell.ActiveDocument!.Peek = null;
        await Idle();

        recorder.Beat("In XAML, the bar is the path of elements. Choose one to select its tag.",
            "In a zammel file, the bar is the path of elements around the caret, from the window down to the button. Choose the StackPanel, and its start tag is selected.");
        (_, editor) = await GuideCodeAsync(stage, "MainWindow.xaml");
        var button = editor.Text.IndexOf("Content=\"Add order\"", StringComparison.Ordinal);
        editor.Select(button, 0);
        await GuideWaitAsync(() => shell.ActiveDocument!.ElementPath.Segments.Count > 3, "the element path");
        await Task.Delay(500);
        bar = recorder.Find<EditorNavigationBar>();
        GuideFocus(recorder, 24, GuideArea(stage, bar, 860), XamlLines(stage, editor, 1, 26));
        await recorder.Hold(1);
        var element = Descendants<Button>(bar).Last(item => item.IsVisible && Descendants<TextBlock>(item).Any(text => text.Text.StartsWith("StackPanel", StringComparison.Ordinal)));
        await recorder.Click(element, () => { element.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); GuidePump(300); }, 2);
    }

    private static async Task RecordBookmarksAsync(GuideStage stage, GuideRecorder recorder)
    {
        var shell = stage.Shell;
        await GuideWorkAsync(stage);
        XamlTuckPanes(stage, "Output", "Problems", "TaskList", "Tasks", "Tests", "Search", "Terminal", "Debugger", "Database");
        var bookmarks = shell.Bookmarks;
        await bookmarks.LoadAsync();
        bookmarks.ClearCommand.Execute(null);
        var (document, editor) = await GuideCodeAsync(stage, "Warehouse.cs");
        editor.Select(0, 0);
        shell.Status = "Ready";
        await Idle();
        try
        {
            recorder.Beat("Return to a line", "Return to a line. Go straight to any line by its number, and bookmark the ones you will need again.");
            await recorder.Hold(2);

            var ship = GuideLineOf(editor, "public Parcel Ship");
            recorder.Beat($"Choose Edit › Go to line…, Ctrl+G, and type {ship}. The editor shows it as you type.",
                $"Choose Edit, then Go to line, or press Control, G. Type {ship}: the editor behind the box already shows that line.");
            await GuideMenuPathAsync(recorder, "_Edit", "Go to line…");
            await GuideWaitAsync(() => shell.Palette.IsOpen, "Go to line");
            // The box and the code it moves behind it.
            recorder.Focus(new Rect(40, 60, 1130, 621));
            await recorder.Hold(0.8);
            var box = recorder.Named<TextBox>("Quick open and command palette");
            await recorder.Type(box, $":{ship}", perFrame: 1);
            await recorder.Hold(1.6);

            recorder.Beat($"+5 counts from the caret, and {ship}:9 adds a column. Enter goes there; Esc goes back.",
                $"Plus 5 means five lines down from the caret, and a second number is the column. Enter goes there. Escape puts you back where you were.");
            recorder.Focus(new Rect(40, 60, 1130, 621));
            await recorder.Type(box, ":+5", perFrame: 1);
            await recorder.Hold(1);
            await recorder.Type(box, $":{ship}:9", perFrame: 1);
            await recorder.Hold(0.8);
            await GuidePaletteChooseAsync(stage, recorder, "Go to line", () => !shell.Palette.IsOpen, exact: false, weight: 1, code: true);

            recorder.Beat("Choose Edit › Toggle bookmark, Ctrl+F2. A ribbon in the margin marks the line.",
                "Choose Edit, then Toggle bookmark, or press Control, F2. A ribbon in the margin marks the line.");
            await GuideMenuPathAsync(recorder, "_Edit", "Toggle bookmark");
            await GuideWaitAsync(() => bookmarks.Items.Count == 1, "the bookmark");
            recorder.Focus(GuideCodeView(stage, 760));
            await recorder.Hold(2);

            recorder.Beat("Bookmark a second place, in another file: line 10 of OrderDesk.cs.",
                "Now mark a second place, in another file. Press Control, P, open OrderDesk dot C S at line 10, and press Control, F2 again.");
            await GuidePaletteOpenAsync(recorder, shell.QuickOpenCommand);
            await GuidePaletteTypeAsync(stage, recorder, "orderdesk.cs:10", "OrderDesk.cs", 0.8);
            await GuidePaletteChooseAsync(stage, recorder, "OrderDesk.cs", () => shell.ActiveDocument?.FileName == "OrderDesk.cs", code: true);
            await Task.Delay(1500);
            shell.ToggleBookmarkCommand.Execute(null);
            await GuideWaitAsync(() => bookmarks.Items.Count == 2, "the second bookmark");
            recorder.Focus(GuideCodeView(stage, 760));
            await recorder.Hold(1.6, "click");

            recorder.Beat("Edit › Show bookmarks lists them in the Task List, each with its code.",
                "Choose Edit, then Show bookmarks. The Task List has them all, from every file, each with the code on its line.");
            await GuideMenuPathAsync(recorder, "_Edit", "Show bookmarks");
            await GuideWaitAsync(() => recorder.FindAll<DataGrid>(grid => XamlName(grid) == "Bookmarks").Any(), "the bookmarks");
            var grid = recorder.Named<DataGrid>("Bookmarks");
            await recorder.Hold(1);
            recorder.Focus(GuideTop(stage, grid, 190));
            await recorder.Hold(1.4);

            recorder.Beat("Click a bookmark's label to name it.", "Click the label of a bookmark to give it a name, such as check stock first, so you know why you marked it.");
            var first = bookmarks.Items.First(item => item.FileName == "Warehouse.cs");
            var labels = GuideArea(stage, grid);
            recorder.Focus(new Rect(labels.Left, labels.Top - 160, 780, 429));
            await GuideTypeCellAsync(recorder, grid, first, 0, "Check stock first");
            await recorder.PointAt(recorder.Find<TabItem>(tab => tab.Header as string == "Bookmarks"), 0.3);
            await recorder.Hold(1.4);

            recorder.Beat("F8 goes to the next bookmark, in any file. Shift+F8 goes to the one before.",
                "F8 goes to the next bookmark, whichever file it is in, and Shift, F8 to the one before. The status bar says which one you are at.");
            // The code and the list under it.
            recorder.Focus(new Rect(0, 100, 1330, 732));
            await shell.NextBookmarkCommand.ExecuteAsync(null);
            await GuideWaitAsync(() => shell.ActiveDocument?.FileName == "Warehouse.cs", "the next bookmark");
            await recorder.Hold(1.6, "click");
            await shell.PreviousBookmarkCommand.ExecuteAsync(null);
            await GuideWaitAsync(() => shell.ActiveDocument?.FileName == "OrderDesk.cs", "the bookmark before");
            await recorder.Hold(1.6, "click");

            recorder.Beat("A bookmark stays with its line: add lines above it, and it moves down.",
                "A bookmark stays with its line. Go back to Ship, add two lines above it, and the bookmark moves down with the method. The list follows.");
            await shell.NextBookmarkCommand.ExecuteAsync(null);
            await GuideWaitAsync(() => shell.ActiveDocument?.FileName == "Warehouse.cs", "Warehouse.cs");
            editor = GuideToolsEditor(stage);
            await Task.Delay(600);
            var above = editor.Document.GetLineByNumber(ship - 1).Offset;
            await recorder.Hold(0.6);
            recorder.Focus(GuideCodeView(stage));
            await XamlTypeAsync(recorder, editor, above, 0, "    // Orders over 500 need a second check.\n    // See the shipping guide.\n", perFrame: 6);
            await GuideWaitAsync(() => first.Line == ship + 2, "the bookmark to move");
            await recorder.Hold(0.8);
            recorder.Focus(new Rect(0, 100, 1330, 732));
            await recorder.Hold(1.6);

            recorder.Beat("The X on its row removes a bookmark. Clear all removes the rest.",
                "When you are done with one, the X on its row removes it. Clear all removes the rest.");
            recorder.Focus(GuideTop(stage, grid, 190));
            var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(first);
            await recorder.Click(GuideRecorder.Named<Button>(row, "Remove bookmark"), 1.4);
            await recorder.PointAt(recorder.Find<Button>(button => button.Command == bookmarks.ClearCommand), 1.4);
        }
        finally
        {
            bookmarks.ClearCommand.Execute(null);
            bookmarks.PaneTab = 0;
            await GuideCloseTabsAsync(stage);
        }
    }

    private static async Task RecordSessionsAsync(GuideStage stage, GuideRecorder recorder)
    {
        var shell = stage.Shell;
        var project = await GuideWorkAsync(stage);
        var folder = Path.GetDirectoryName(project)!;
        const string Branch = "fix-labels";
        GuideRemoveRepository(folder);
        // Off camera: a repository with a second branch, and the tabs that branch had.
        await File.WriteAllTextAsync(Path.Combine(folder, ".gitignore"), "bin/\nobj/\n");
        await GuideGitAsync(stage, folder, "init", "-b", "main");
        await GuideGitAsync(stage, folder, "add", ".");
        await GuideGitAsync(stage, folder, "commit", "-m", "Order desk");
        await GuideGitAsync(stage, folder, "switch", "-c", Branch);
        try
        {
            await shell.CloseWorkspaceAsync();
            await LoadSettledWorkspaceAsync(shell, project);
            GuideShowFiles(stage);
            foreach (var name in new[] { "OrderDesk.cs", "OrderTests.cs" }) await shell.OpenDocumentAsync(Path.Combine(folder, name));
            await Task.Delay(1500);
            await shell.Session.SaveNowAsync();
            await GuideGitAsync(stage, folder, "switch", "main");
            await shell.Session.CheckBranchAsync();
            await GuideCloseTabsAsync(stage);
            foreach (var name in new[] { "MainWindow.xaml", "CounterViewModel.cs", "Warehouse.cs" }) await shell.OpenDocumentAsync(Path.Combine(folder, name));
            await Idle();
            GuideCaret(GuideToolsEditor(stage), "public Parcel Ship", 0);
            GuideOwnRecents(stage);
            await Task.Delay(6000);
            shell.Status = "Ready";
            await Idle();

            recorder.Beat("Restore tabs by workspace",
                "Restore your tabs. WpfStudio remembers which files each solution had open, and which ones you had on each Git branch.");
            await recorder.Hold(2);

            recorder.Beat("Right-click a tab you keep coming back to, and choose Pin tab. It moves to the front.",
                "Right-click a tab you keep coming back to, and choose Pin tab. It moves to the front of the row, and stays there.");
            await GuideTabMenuAsync(stage, recorder, "Warehouse.cs", "Pin tab");
            await recorder.Hold(1);

            recorder.Beat("Close all tabs closes the others, and leaves pinned tabs open.",
                "Close all tabs, on the same menu, closes the others. The pinned tab stays.");
            await GuideTabMenuAsync(stage, recorder, "MainWindow.xaml", "Close all tabs");
            await GuideWaitAsync(() => shell.OpenTabs.Count == 1, "the other tabs to close");
            await recorder.Hold(1.2);

            recorder.Beat("Closed one too many? Reopen closed tab, Alt+Shift+T, brings back the last one.",
                "Closed one too many? Choose Reopen closed tab, or press Alt, Shift, T. The last one you closed comes back first, with its caret where it was. Press it again for the one before.");
            await GuideTabMenuAsync(stage, recorder, "Warehouse.cs", "Reopen closed tab");
            await GuideWaitAsync(() => shell.OpenTabs.Count == 2, "the closed tab");
            await recorder.Hold(1);
            await shell.ReopenClosedTabCommand.ExecuteAsync(null);
            await GuideWaitAsync(() => shell.OpenTabs.Count == 3, "the other closed tab");
            await recorder.Hold(1.4, "click");

            recorder.Beat("Close the solution, and open it again from Recent on the Start page.",
                "Now close the whole solution from the File menu, and open it again from Recent, on the Start page.");
            await shell.Session.SaveNowAsync();
            await GuideMenuPathAsync(recorder, "_File", GuideMenuHeader(recorder, "_File", shell.CloseSolutionCommand));
            await recorder.Until(() => shell.Workspace is null && !shell.IsBusy, "the solution to close");
            GuideOwnRecents(stage);
            await recorder.Hold(0.8);
            var recent = recorder.Find<Button>(button => button.Command == shell.OpenRecentCommand && button.IsVisible);
            recorder.Focus(80, recent, recorder.Find<TextBlock>(text => text.Text == "RECENT"));
            await recorder.Click(recent, 0.4);

            recorder.Beat("Its tabs come back in their order, with the one you were in at the front.",
                "Its tabs come back in their order, pins included, with the one you were in at the front and the caret where you left it.");
            await recorder.Until(() => shell.Workspace is not null && !shell.IsBusy && shell.OpenTabs.Count == 3, "the tabs to come back", 120);
            await shell.Session.Restoring;
            await GuideWaitAsync(() => !shell.IsProjectModelRefreshing, "the project model");
            GuideShowFiles(stage);
            await Task.Delay(2500);
            await recorder.Hold(2);

            recorder.Beat("Branches keep their own tabs. Switch to fix-labels, here in Git changes.",
                "Each Git branch keeps its own tabs too. Switch to the branch fix-labels: here in Git changes, but a terminal or another program will do as well.");
            await GuideWaitAsync(() => !shell.IsProjectModelRefreshing, "the project model");
            await shell.OpenGitCommand.ExecuteAsync(null);
            var git = shell.Features.Git;
            await recorder.Until(() => recorder.FindAll<GitPane>().Any() && !git.IsBusy && git.Branch == "main", "Git changes");
            await Task.Delay(1500);
            await recorder.Hold(0.8, "click");
            var picker = recorder.Named<ToggleButton>("Branch");
            await recorder.Click(picker, () => { picker.IsChecked = true; GuidePump(600); }, 0.6);
            var branches = recorder.Named<ListBox>("Local branches");
            recorder.Focus(40, picker, branches);
            var other = GuideContainer(branches, Branch);
            await recorder.Click(other, () => git.SelectedBranch = Branch, 0.6);
            var switching = recorder.Named<Button>("Switch to selected branch");
            recorder.Focus(40, picker, branches, switching);
            await recorder.Click(switching, () => { git.SwitchBranchCommand.Execute(null); GuidePump(800); recorder.Focus((Rect?)null); }, 0.6);
            await recorder.Until(() => !git.IsBusy && git.Branch == Branch, "the branch");
            await shell.Session.CheckBranchAsync();
            await GuideWaitAsync(() => shell.Session.HasOffer && !shell.IsProjectModelRefreshing && !shell.IsBusy, "the offer of the branch's tabs");
            GuideShowFiles(stage);
            await recorder.Hold(1);

            recorder.Beat("The tabs stay until you ask: Ctrl+Shift+P, then Reopen this branch's tabs.",
                "WpfStudio remembers two other tabs for this branch, and leaves the choice to you. Press Control, Shift, P, and choose Reopen this branch's tabs. Keep current tabs is the other answer.");
            await GuidePaletteOpenAsync(recorder, shell.CommandPaletteCommand);
            await GuidePaletteTypeAsync(stage, recorder, "> branch's tabs", "Reopen this branch's tabs", 1.4);
            await GuidePaletteChooseAsync(stage, recorder, "Reopen this branch's tabs", () => !shell.Session.HasOffer && shell.OpenTabs.Count == 3, weight: 0.4);

            recorder.Beat("OrderDesk.cs and OrderTests.cs are back, and the pinned tab stayed.",
                "The files you had open on fix-labels are back: OrderDesk and its tests. The pinned tab stayed, and a tab with unsaved changes would have too.");
            await shell.Session.Restoring;
            await shell.OpenDocumentAsync(Path.Combine(folder, "OrderDesk.cs"));
            await Task.Delay(2500);
            GuideShowFiles(stage);
            await recorder.Hold(2);

            recorder.Beat("Settings › Files and saving › Tabs turns either one off.",
                "If you would rather start clean, Settings, Files and saving has a switch for each: one for reopening tabs, and one for keeping them per branch.");
            var settings = await GuideSettingsAsync(stage, recorder, ShellViewModel.FilesPage);
            var heading = GuideAgentsHeading(settings, "TABS");
            GuideAgentsScrollTo(settings, heading, 24);
            await Idle();
            recorder.Focus(GuideAgentsArea(stage, 24, heading, GuideAncestor<Border>(Descendants<CheckBox>(settings).First(check => check.IsVisible && Descendants<TextBlock>(check).Any(text => text.Text.StartsWith("Reopen tabs", StringComparison.Ordinal))))));
            await recorder.Hold(2.4);
            shell.CloseSettingsCommand.Execute(null);
        }
        finally
        {
            await GuideCloseTabsAsync(stage);
            foreach (var pane in ((DockingManager)stage.Window.FindName("DockManager")).Layout.Descendents().OfType<LayoutDocument>().Where(tab => tab.Title == "Git changes").ToArray()) pane.Close();
            await shell.Session.ForgetSavedTabsCommand.ExecuteAsync(null);
            await shell.CloseWorkspaceAsync();
            GuideRemoveRepository(folder);
        }
    }

    private static async Task RecordLayoutsAsync(GuideStage stage, GuideRecorder recorder)
    {
        const string Mine = "Review";
        var shell = stage.Shell;
        var project = await GuideWorkAsync(stage);
        var folder = Path.GetDirectoryName(project)!;
        var layouts = shell.WindowLayouts;
        await shell.OpenDocumentAsync(Path.Combine(folder, "MainWindow.xaml"));
        await GuideCodeAsync(stage, "Warehouse.cs");
        if (layouts.Catalog.Find(Mine) is not null) await layouts.DeleteAsync(Mine);
        shell.Status = "Ready";
        await Idle();
        try
        {
            recorder.Beat("Switch window layouts",
                "Switch window layouts. A layout is an arrangement of the tool panes around your code. The open files stay as they are, whichever layout you choose.");
            await recorder.Hold(2);

            recorder.Beat("Choose View › Layout › Apply layout › Focus. The tool panes step aside.",
                "Choose View, Layout, Apply layout, then Focus. Every tool pane steps aside, and the code has the whole window.");
            await GuideMenuDeepAsync(recorder, () => shell.Status.Contains("applied", StringComparison.Ordinal), "_View", "Layout", "Apply layout", "_3 Focus");
            await recorder.Hold(1.8);

            recorder.Beat("Apply layout 1: Default, in the command palette, brings them back.",
                "The command palette has the layouts too, by number. Choose Apply layout 1, Default, and the panes are back.");
            await GuidePaletteOpenAsync(recorder, shell.CommandPaletteCommand);
            await GuidePaletteTypeAsync(stage, recorder, "> apply layout", "Apply layout 1: Default", 1.2);
            await GuidePaletteChooseAsync(stage, recorder, "Apply layout 1: Default", () => shell.Status.StartsWith("Default", StringComparison.Ordinal), weight: 1.4);

            recorder.Beat("Arrange the panes for one kind of work: close the two on the right, and show Tests.",
                "Now arrange the panes for one kind of work, such as reviewing. Close the two on the right, WPF Explorer and Agents, and choose View, then Tests, to put the tests under the code.");
            foreach (var id in new[] { "WpfTools", "Agents" })
                await recorder.Click(GuideHideButton(stage, recorder, id), () => { GuideTool(stage, id).Hide(); GuidePump(400); }, 0.7);
            await GuideMenuPathAsync(recorder, "_View", "Tests");
            await GuideWaitAsync(() => GuideTool(stage, "Tests").IsSelected, "the Tests pane");
            await recorder.Hold(1.4);

            recorder.Beat("Choose View › Layout › Save layout as…, and name it Review.",
                "Choose View, Layout, then Save layout as, and name it Review.");
            await GuideMenuDeepAsync(recorder, () => layouts.Dialog.IsOpen, "_View", "Layout", "Save layout as…");
            var dialog = recorder.Find<WindowLayoutDialog>();
            var name = GuideRecorder.Named<ComboBox>(dialog, "Layout name");
            recorder.Focus(GuideAncestor<Border>(GuideAncestor<StackPanel>(name)), 60);
            await GuideTypeAsync(recorder, name, Mine);
            await recorder.Hold(0.6);
            var save = Descendants<Button>(dialog).First(button => button.IsVisible && button.Command == layouts.Dialog.SaveCommand);
            await recorder.Click(save, () => { layouts.Dialog.SaveCommand.Execute(null); GuidePumpUntil(() => !layouts.Dialog.IsOpen, 10, () => "the layout to be saved"); recorder.Focus((Rect?)null); }, 1);

            recorder.Beat("Manage layouts… renames, deletes and reorders them. Move Review up to number 2.",
                "Manage layouts, on the same menu, renames, deletes and reorders them. Move Review up twice, and it is layout number 2.");
            await GuideMenuDeepAsync(recorder, () => layouts.Dialog.IsOpen, "_View", "Layout", "Manage layouts…");
            var items = GuideRecorder.Named<ListBox>(dialog, "Window layouts");
            recorder.Focus(GuideAncestor<Border>(GuideAncestor<StackPanel>(items)), 60);
            var mine = layouts.Dialog.Items.First(item => item.Name == Mine);
            await recorder.Click(GuideContainer(items, mine), () => layouts.Dialog.Selected = mine, 0.8);
            for (var move = 0; move < 2; move++)
                await recorder.Click(GuideRecorder.Named<Button>(dialog, "Move up"), () => { layouts.Dialog.MoveUpCommand.Execute(null); GuidePump(400); }, 0.8);
            await recorder.Click(Descendants<Button>(dialog).First(button => button.IsVisible && button.Content as string == "Close"), () => { layouts.Dialog.CloseCommand.Execute(null); GuidePump(300); recorder.Focus((Rect?)null); }, 0.4);

            recorder.Beat("In Settings › Appearance, let a layout switch by itself: Focus for XAML files.",
                "A layout can also switch by itself. In Settings, on the Appearance page, choose Focus for when a zammel file is active. Debugging already has a layout of its own.");
            var settings = await GuideSettingsAsync(stage, recorder, ShellViewModel.AppearancePage);
            var heading = GuideAgentsHeading(settings, "WINDOW LAYOUTS");
            GuideAgentsScrollTo(settings, heading, 24);
            await Idle();
            var rule = GuideRecorder.Named<ComboBox>(settings, "When a XAML file is active, use layout");
            recorder.Focus(GuideAgentsArea(stage, 24, heading, GuideAncestor<Border>(GuideAncestor<StackPanel>(rule))));
            await recorder.Hold(1.2);
            await GuideChooseAsync(recorder, rule, "Focus", 1.2);
            await GuideCloseSettingsAsync(stage, recorder);

            recorder.Beat("Go to MainWindow.xaml, and the panes step aside. Go back to C#, and they return.",
                "Go to MainWindow dot zammel, and the panes step aside. Go back to Warehouse dot C S, and they return as you left them.");
            recorder.Focus((Rect?)null);
            await GuideTabAsync(stage, recorder, "MainWindow.xaml", () => !GuideTool(stage, "Explorer").IsVisible);
            await recorder.Hold(1.6);
            await GuideTabAsync(stage, recorder, "Warehouse.cs", () => GuideTool(stage, "Explorer").IsVisible);
            await recorder.Hold(1.6);
        }
        finally
        {
            layouts.XamlLayout = WindowLayoutsViewModel.DontSwitch;
            await GuideWaitAsync(() => !layouts.IsSwitching, "the layout rules");
            if (layouts.Catalog.Find(Mine) is not null) await layouts.DeleteAsync(Mine);
            await layouts.ApplyCommand.ExecuteAsync("Default");
            await GuideCloseTabsAsync(stage);
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Off camera: the practice project open in the default layout, with no file open and related files nested, so each of these scenes
    /// starts from the same window. Returns the project's path.
    /// </summary>
    private static async Task<string> GuideWorkAsync(GuideStage stage)
    {
        var shell = stage.Shell;
        var project = Path.Combine(stage.Practice, "OrderDesk", "CounterApp.csproj");
        if (!File.Exists(Path.Combine(stage.Practice, "OrderDesk", "obj", "project.assets.json")))
        {
            var restored = await new Workspace.BuildService().RunAsync(new(project, Contracts.BuildOperation.Restore));
            if (restored.ExitCode != 0) throw new InvalidOperationException("The practice project did not restore.");
        }
        if (!string.Equals(shell.Workspace?.Path, project, StringComparison.OrdinalIgnoreCase)) await LoadSettledWorkspaceAsync(shell, project);
        await GuideCloseTabsAsync(stage);
        await shell.WindowLayouts.ApplyCommand.ExecuteAsync("Default");
        await Idle();
        GuideTool(stage, "Explorer").IsSelected = true;
        GuideTool(stage, "WpfTools").IsSelected = true;
        GuideTool(stage, "Output").IsSelected = true;
        shell.Explorer.NestingMode = Core.Projects.FileNesting.FileNestingMode.VisualStudio;
        GuideShowFiles(stage);
        GuideKeepOutsideHidden(stage);
        GuideOwnRecents(stage);
        shell.OutputLogs.ClearCommand.Execute(null);
        shell.Status = "Ready";
        await Idle();
        return project;
    }

    /// <summary>Off camera: closes every tab without its changes, pinned ones too.</summary>
    private static async Task GuideCloseTabsAsync(GuideStage stage)
    {
        var shell = stage.Shell;
        foreach (var tab in shell.OpenTabs.ToArray())
        {
            if (tab.IsPinned) await shell.TogglePinTabCommand.ExecuteAsync(tab);
            if (tab is EditorViewModel document) await shell.CloseDocumentAsync(document, discardChanges: true);
        }
        await shell.CloseAllDocumentsCommand.ExecuteAsync(null);
        await Idle();
    }

    /// <summary>Off camera: expands the project in Solution Explorer.</summary>
    private static void GuideShowFiles(GuideStage stage)
    {
        foreach (var node in stage.Shell.Explorer.Nodes) node.IsExpanded = true;
        GuideHideOutside(stage);
    }

    /// <summary>
    /// Takes the ".." folder out of Solution Explorer. The tree lists the files xunit's package adds from this user's package folder,
    /// which the package marks as not visible (Visible=False); Visual Studio leaves them out. Until WpfStudio does, no frame leads there.
    /// </summary>
    private static void GuideHideOutside(GuideStage stage)
    {
        foreach (var node in stage.Shell.Explorer.Nodes)
            foreach (var outside in node.Children.Where(child => child.Name == "..").ToArray()) node.Children.Remove(outside);
    }

    private static DispatcherTimer? _guideOutside;

    /// <summary>Keeps that folder out until the recording ends: a refresh of the project model, which can come at any time, lists it again.</summary>
    private static void GuideKeepOutsideHidden(GuideStage stage)
    {
        if (_guideOutside is not null) return;
        _guideOutside = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(30) };
        _guideOutside.Tick += (_, _) => GuideHideOutside(stage);
        _guideOutside.Start();
    }

    /// <summary>Leaves only the practice project among the recent ones: the test opened others, whose folders are this computer's.</summary>
    private static void GuideOwnRecents(GuideStage stage)
    {
        var recents = stage.Shell.RecentWorkspaces;
        foreach (var path in recents.Where(path => !path.EndsWith(Path.Combine("OrderDesk", "CounterApp.csproj"), StringComparison.OrdinalIgnoreCase)).ToArray()) recents.Remove(path);
    }

    /// <summary>Off camera: opens a practice file and waits until its lenses, hints and colours have settled.</summary>
    private static async Task<(EditorViewModel Document, EditorSurface Editor)> GuideCodeAsync(GuideStage stage, string name)
    {
        await stage.Shell.OpenDocumentAsync(Path.Combine(stage.Practice, "OrderDesk", name));
        await Idle();
        var document = stage.Shell.ActiveDocument ?? throw new InvalidOperationException($"{name} did not open.");
        await GuideWaitAsync(() => !stage.Shell.IsProjectModelRefreshing, "the project model");
        await Task.Delay(4000);
        await SettleAsync(document);
        return (document, GuideToolsEditor(stage));
    }

    private static void GuideCaret(EditorSurface editor, string text, int after)
    {
        var at = editor.Text.IndexOf(text, StringComparison.Ordinal);
        if (at < 0) throw new InvalidOperationException($"The file has no '{text}'.");
        editor.Select(at + after, 0);
    }

    private static LayoutAnchorable GuideTool(GuideStage stage, string id) =>
        ((DockingManager)stage.Window.FindName("DockManager")).Layout.Descendents().OfType<LayoutAnchorable>().Single(tool => tool.ContentId == id);

    private static T GuideField<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(owner)!;

    private static T? GuideAncestorOrNull<T>(DependencyObject element) where T : DependencyObject
    {
        for (var parent = System.Windows.Media.VisualTreeHelper.GetParent(element); parent is not null; parent = System.Windows.Media.VisualTreeHelper.GetParent(parent))
            if (parent is T found) return found;
        return null;
    }

    private static TreeViewItem GuideExplorerItem(GuideRecorder recorder, string name) =>
        recorder.Find<TreeViewItem>(item => item.DataContext is ExplorerNode node && node.Name == name);

    // ---- The palette

    /// <summary>Opens the palette with a command, as its shortcut does.</summary>
    private static async Task GuidePaletteOpenAsync(GuideRecorder recorder, System.Windows.Input.ICommand open)
    {
        open.Execute(null);
        await GuideWaitAsync(() => recorder.FindAll<CommandPaletteOverlay>().Any(), "the palette");
        await recorder.Hold(0.6, "click");
    }

    private static async Task GuidePaletteTypeAsync(GuideStage stage, GuideRecorder recorder, string query, string expect, double look, bool exact = true)
    {
        await GuideWaitAsync(() => recorder.FindAll<CommandPaletteOverlay>().Any(), "the palette");
        recorder.Focus(GuidePaletteArea(stage, recorder));
        await recorder.Type(recorder.Named<TextBox>("Quick open and command palette"), query, perFrame: query.Length > 8 ? 2 : 1);
        await GuideWaitAsync(() => GuidePaletteEntry(stage, expect, exact) is not null, $"'{expect}' in the palette");
        await recorder.Hold(look);
    }

    /// <summary>Chooses an entry; the frame shows what it led to, in the whole window.</summary>
    private static async Task GuidePaletteChooseAsync(GuideStage stage, GuideRecorder recorder, string label, Func<bool> done, bool exact = true, double weight = 1, bool code = false, bool stays = false)
    {
        var palette = stage.Shell.Palette;
        var entry = GuidePaletteEntry(stage, label, exact) ?? throw new InvalidOperationException($"The palette has no '{label}'.");
        var row = recorder.Find<ListBoxItem>(item => ReferenceEquals(item.DataContext, entry));
        await recorder.Click(row, () =>
        {
            palette.Selected = entry;
            palette.ExecuteCommand.Execute(null);
            GuidePumpUntil(() => (stays || !palette.IsOpen) && done(), 30, () => $"what '{label}' leads to; the status says: {stage.Shell.Status}");
            GuidePump(900);
            recorder.Focus(code ? GuideCodeView(stage) : null);
        }, weight);
    }

    private static PaletteEntry? GuidePaletteEntry(GuideStage stage, string label, bool exact) =>
        stage.Shell.Palette.Results.FirstOrDefault(entry => exact ? entry.Label == label : entry.Label.StartsWith(label, StringComparison.Ordinal));

    private static Rect GuidePaletteArea(GuideStage stage, GuideRecorder recorder)
    {
        var overlay = recorder.Find<CommandPaletteOverlay>();
        var card = GuideArea(stage, Descendants<Border>(overlay).First(border => border.Width == 660));
        // The list grows and shrinks as one types; the view keeps still.
        var area = new Rect(card.Left, card.Top, card.Width, Math.Max(card.Height, 330));
        area.Inflate(30, 30);
        return area;
    }

    // ---- Menus, tabs and settings

    /// <summary>The header of the item of a menu that runs <paramref name="command"/>.</summary>
    private static string GuideMenuHeader(GuideRecorder recorder, string menu, System.Windows.Input.ICommand command) =>
        (string)recorder.Find<MenuItem>(item => item.Header as string == menu).Items.OfType<MenuItem>().First(item => item.Command == command).Header;

    /// <summary>Opens a menu, each submenu on the way, and chooses the last item; its frame is kept once <paramref name="done"/>.</summary>
    private static async Task GuideMenuDeepAsync(GuideRecorder recorder, Func<bool> done, params string[] path)
    {
        var opened = new List<MenuItem>();
        for (var level = 0; level < path.Length; level++)
        {
            var header = path[level];
            var owner = level == 0 ? null : opened[^1];
            var item = recorder.Find<MenuItem>(item => item.Header as string == header && (owner is null || ItemsControl.ItemsControlFromItemContainer(item) == owner));
            if (level == 0) recorder.Focus(item, 60);
            else recorder.Focus(30, [.. opened, item]);
            if (level < path.Length - 1)
            {
                await recorder.Click(item, () => { item.IsSubmenuOpen = true; GuidePump(300); }, 0.4);
                opened.Add(item);
                continue;
            }
            await recorder.Hold(0.6);
            await recorder.Click(item, () =>
            {
                GuideInvoke(item, wait: 0);
                foreach (var menu in Enumerable.Reverse(opened)) menu.IsSubmenuOpen = false;
                GuidePump(400);
                GuidePumpUntil(done, 30, () => $"what {string.Join(" › ", path)} does");
                recorder.Focus((Rect?)null);
            }, 0.6);
        }
    }

    private static LayoutDocumentTabItem GuideTabItem(GuideRecorder recorder, string name) =>
        recorder.Find<LayoutDocumentTabItem>(tab => tab.Model?.Title.TrimEnd('*', ' ') == name);

    /// <summary>Chooses a tab; its frame is kept once <paramref name="done"/>.</summary>
    private static async Task GuideTabAsync(GuideStage stage, GuideRecorder recorder, string name, Func<bool> done)
    {
        var tab = GuideTabItem(recorder, name);
        await recorder.Click(tab, () => { tab.Model.IsActive = true; GuidePumpUntil(done, 30, () => name); GuidePump(600); });
    }

    /// <summary>Right-clicks a tab and chooses an item of its menu.</summary>
    private static async Task GuideTabMenuAsync(GuideStage stage, GuideRecorder recorder, string name, string item)
    {
        var tab = GuideTabItem(recorder, name);
        var manager = (DockingManager)stage.Window.FindName("DockManager");
        var menu = manager.DocumentContextMenu;
        var strip = GuideArea(stage, tab);
        recorder.Focus(new Rect(Math.Max(0, strip.Left - 60), strip.Top - 20, 640, 360));
        await recorder.Click(tab, () =>
        {
            menu.DataContext = manager.GetLayoutItemFromModel(tab.Model);
            menu.PlacementTarget = tab;
            menu.Placement = PlacementMode.Relative;
            (menu.HorizontalOffset, menu.VerticalOffset) = (tab.ActualWidth / 2, tab.ActualHeight / 2);
            menu.IsOpen = true;
            GuidePump(300);
        }, 0.7);
        var entry = recorder.Find<MenuItem>(entry => entry.Header as string == item && ItemsControl.ItemsControlFromItemContainer(entry) == menu);
        await recorder.Click(entry, () => { GuideInvoke(entry, wait: 0); menu.IsOpen = false; GuidePump(700); recorder.Focus((Rect?)null); }, 1);
    }

    /// <summary>The button of a tool pane's title that hides the pane.</summary>
    private static FrameworkElement GuideHideButton(GuideStage stage, GuideRecorder recorder, string id)
    {
        var title = recorder.Find<AnchorablePaneTitle>(title => title.Model?.ContentId == id);
        return Descendants<Button>(title).Last(button => button.IsVisible);
    }

    /// <summary>Opens Tools › Settings… and one of its pages.</summary>
    private static async Task<SettingsView> GuideSettingsAsync(GuideStage stage, GuideRecorder recorder, string page)
    {
        await GuideMenuPathAsync(recorder, "_Tools", "Settings…");
        await recorder.Until(() => recorder.FindAll<SettingsView>().Any(view => view.IsVisible), "Settings");
        var settings = recorder.Find<SettingsView>(view => view.IsVisible);
        GuideAgentsHideProfilePaths(stage);
        var pages = GuideRecorder.Named<ListBox>(settings, "Settings pages");
        var entry = Descendants<ListBoxItem>(pages).First(entry => entry.Tag as string == page);
        recorder.Focus(GuideAgentsArea(stage, 30, pages));
        await recorder.Click(entry, () => { stage.Shell.SettingsPage = page; GuidePump(500); }, 0.6);
        GuideAgentsHideProfilePaths(stage);
        return settings;
    }

    /// <summary>Closes Settings, the camera going back to the whole window.</summary>
    private static async Task GuideCloseSettingsAsync(GuideStage stage, GuideRecorder recorder)
    {
        var settings = recorder.Find<SettingsView>(view => view.IsVisible);
        var close = Descendants<Button>(settings).First(button => button.IsVisible && button.Command == stage.Shell.CloseSettingsCommand);
        await recorder.Click(close, () =>
        {
            stage.Shell.CloseSettingsCommand.Execute(null);
            GuidePump(400);
            recorder.Focus((Rect?)null);
        }, 0.5);
    }

    // ---- Areas

    /// <summary>The left of the active editor, its tab and navigation bar above it, or as far down as shows the caret's line: where the code is.</summary>
    private static Rect GuideCodeView(GuideStage stage, double width = 960)
    {
        var editor = GuideToolsEditor(stage);
        var bounds = GuideToolsBounds(stage, editor);
        var height = width * 11 / 20;
        var top = bounds.Top - 90;
        var view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        var caret = view.GetVisualPosition(editor.TextArea.Caret.Position, ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineBottom).Y - view.ScrollOffset.Y;
        var shown = view.TranslatePoint(new Point(0, caret), (UIElement)stage.Window.Content).Y + 70;
        if (shown > top + height) top = Math.Min(shown, bounds.Bottom + 10) - height;
        return new Rect(Math.Max(0, bounds.Left - 12), Math.Max(0, top), width, height);
    }

    /// <summary>The top of an element, at most <paramref name="height"/> of it, with room above it for its tabs.</summary>
    private static Rect GuideTop(GuideStage stage, FrameworkElement element, double height)
    {
        var area = GuideArea(stage, element);
        return new Rect(area.Left, area.Top - 90, area.Width, Math.Min(area.Height, height) + 100);
    }

    /// <summary>Where an element of a pop-up is, in the window's units.</summary>
    private static Rect GuidePopupArea(GuideStage stage, FrameworkElement element)
    {
        var root = (FrameworkElement)stage.Window.Content;
        return new Rect(root.PointFromScreen(element.PointToScreen(new Point(0, 0))), root.PointFromScreen(element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight))));
    }

    /// <summary>Clicks a cell of a grid and types into it.</summary>
    private static async Task GuideTypeCellAsync(GuideRecorder recorder, DataGrid grid, object item, int column, string text)
    {
        grid.ScrollIntoView(item);
        grid.UpdateLayout();
        var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(item);
        var cell = Descendants<DataGridCell>(row).First(cell => cell.Column == grid.Columns[column]);
        await recorder.Click(cell, () =>
        {
            grid.SelectedItem = item;
            grid.CurrentCell = new DataGridCellInfo(item, grid.Columns[column]);
            cell.Focus();
            grid.BeginEdit();
            GuidePump(200);
        }, 0.4);
        await recorder.Type(Descendants<TextBox>(cell).First(), text);
        grid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true);
        await Idle();
    }

    // ---- The practice repository

    /// <summary>Runs Git in the practice project as nobody in particular: neither this computer's settings nor its user's name reach the commits.</summary>
    private static async Task GuideGitAsync(GuideStage stage, string folder, params string[] arguments)
    {
        var settings = Path.Combine(stage.Data, "guide-git.config");
        if (!File.Exists(settings)) await File.WriteAllTextAsync(settings, "[user]\n\tname = Order desk\n\temail = desk@example.com\n[core]\n\tautocrlf = false\n");
        var start = new ProcessStartInfo("git") { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        start.Environment["GIT_CONFIG_GLOBAL"] = settings;
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        using var git = Process.Start(start)!;
        var output = git.StandardOutput.ReadToEndAsync();
        var error = git.StandardError.ReadToEndAsync();
        await git.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
        if (git.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', arguments)}: {await output}{await error}");
    }

    /// <summary>Takes the practice repository away. Git marks its objects read-only, which would stop the folder from being deleted.</summary>
    private static void GuideRemoveRepository(string folder)
    {
        var repository = Path.Combine(folder, ".git");
        if (!Directory.Exists(repository)) return;
        foreach (var file in Directory.EnumerateFiles(repository, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        try { Directory.Delete(repository, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        File.Delete(Path.Combine(folder, ".gitignore"));
    }
}
