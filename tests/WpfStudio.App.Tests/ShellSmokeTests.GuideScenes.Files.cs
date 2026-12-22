using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.Keymap;
using WpfStudio.App.Features.QuickLook;
using WpfStudio.Core;
using WpfStudio.App.ViewModels;
using WpfStudio.App.Views.Shell;
using WpfStudio.Contracts;
using WpfStudio.Core.Keymap;
using WpfStudio.Core.Projects.FileNesting;
using WpfStudio.Core.Text;
using TextRange = System.Windows.Documents.TextRange;

namespace WpfStudio.App.Tests;

/// <summary>The user guide's Workspace scenes about shortcuts, the explorer and files with a view of their own: Markdown, tables and pictures.</summary>
public sealed partial class ShellSmokeTests
{
    private static Dictionary<string, Func<GuideStage, GuideRecorder, Task>> FileGuideScenes() => new()
    {
        ["shortcuts"] = RecordShortcutsAsync,
        ["nesting"] = RecordNestingAsync,
        ["markdown"] = RecordMarkdownAsync,
        ["tables"] = RecordTablesAsync,
        ["pictures"] = RecordPicturesAsync,
    };

    private static async Task RecordShortcutsAsync(GuideStage stage, GuideRecorder recorder)
    {
        const string Name = "File structure…";
        var shell = stage.Shell;
        await GuideWorkAsync(stage);
        await GuideCodeAsync(stage, "Warehouse.cs");
        await shell.Keymap.ChangeAsync(map => map.ResetAll());
        var shortcuts = shell.KeyboardShortcuts;
        shortcuts.Filter = "";
        shell.SettingsPage = ShellViewModel.AppearancePage;
        shell.Status = "Ready";
        await Idle();
        try
        {
            recorder.Beat("Find and reassign shortcuts",
                "Find a shortcut, or change one. Every command that has a shortcut is on one page in Settings.");
            await recorder.Hold(2);

            recorder.Beat("Choose Tools › Settings…, Ctrl+,, then Keyboard shortcuts.", "Choose Tools, then Settings, or press Control, comma. Then choose Keyboard shortcuts.");
            var settings = await GuideSettingsAsync(stage, recorder, ShellViewModel.ShortcutsPage);
            var page = recorder.Find<KeyboardShortcutsPage>();
            recorder.Focus(GuideArea(stage, page));
            await recorder.Hold(1.6);

            recorder.Beat("Search by what a command does: structure finds File structure, Alt+\\.",
                "Search by what a command does. Type structure, and there is File structure, on Alt, backslash.");
            var filter = GuideRecorder.Named<TextBox>(page, "Search shortcuts");
            var list = GuideRecorder.Named<ListBox>(page, "Keyboard shortcuts");
            recorder.Focus(GuideShortcutsArea(stage, page));
            await recorder.Type(filter, "structure");
            await recorder.Hold(1.4);

            recorder.Beat("Or search by the keys: Ctrl+K lists every shortcut that starts with them.",
                "Or search by the keys, to see whether they are free. Control, K starts a whole family of two-key shortcuts, the same ones as in Visual Studio.");
            recorder.Focus(GuideShortcutsArea(stage, page));
            await recorder.Type(filter, "Ctrl+K", perFrame: 1);
            await recorder.Hold(1.8);

            recorder.Beat("Back at File structure, choose Record, and press the new keys: Ctrl+K, then Ctrl+M.",
                "Go back to File structure, and choose Record. Press Control, K. It waits a moment for a second key, so press Control, M as well.");
            recorder.Focus(GuideShortcutsArea(stage, page));
            await recorder.Type(filter, "structure", perFrame: 3);
            var row = shortcuts.Rows.First(row => row.Name == Name);
            await recorder.Click(GuideShortcutButton(list, row, "Record a shortcut"), () => { shortcuts.RecordCommand.Execute(row); GuidePump(300); }, 1);
            shortcuts.RecordStroke(new KeyStroke("K", KeyModifiers.Control));
            await recorder.Hold(1, "click");
            shortcuts.RecordStroke(new KeyStroke("M", KeyModifiers.Control));
            await GuideWaitAsync(() => row.Shortcuts.Count == 2, "the new shortcut");
            await recorder.Hold(1.6, "click");

            recorder.Beat("Now both work. The X on the old one removes it.", "The row is marked as changed, and now both shortcuts work. If you don't want the old one, the X beside it removes it.");
            recorder.Focus(GuideShortcutsArea(stage, page));
            var old = row.Shortcuts.First(chip => chip.Text.StartsWith("Alt", StringComparison.Ordinal));
            var remove = Descendants<Button>(GuideContainer(list, row)).First(button => button.IsVisible && ReferenceEquals(button.CommandParameter, old));
            await recorder.Click(remove, () => { shortcuts.RemoveCommand.Execute(old); GuidePumpUntil(() => row.Shortcuts.Count == 1, 10, () => "the old shortcut to go"); }, 1.6);

            recorder.Beat("Keys that are taken say so. Ctrl+G is Go to line: Reassign moves it, Cancel leaves it.",
                "If the keys are taken, it says by what. Control, G already goes to a line. Reassign would move it here. Cancel leaves both as they are.");
            recorder.Focus(GuideShortcutsArea(stage, page));
            await recorder.Click(GuideShortcutButton(list, row, "Record a shortcut"), () => { shortcuts.RecordCommand.Execute(row); GuidePump(300); }, 0.5);
            shortcuts.RecordStroke(new KeyStroke("G", KeyModifiers.Control));
            await GuideWaitAsync(() => row.HasCandidate, "the conflict");
            await recorder.Hold(1.8, "click");
            var cancel = Descendants<Button>(GuideContainer(list, row)).First(button => button.IsVisible && button.Content as string == "Cancel");
            await recorder.Click(cancel, () => { shortcuts.CancelRecordingCommand.Execute(null); GuidePump(200); }, 0.8);

            recorder.Beat("Changes work at once, and the command palette shows the new keys.",
                "Changes work at once. Close Settings, and the command palette shows the new keys beside the command.");
            await GuideCloseSettingsAsync(stage, recorder);
            await GuidePaletteOpenAsync(recorder, shell.CommandPaletteCommand);
            await GuidePaletteTypeAsync(stage, recorder, "> file structure", Name, 1.8);
            await GuidePaletteChooseAsync(stage, recorder, Name, () => true, weight: 0.2, stays: true);
            await GuideWaitAsync(() => shell.Palette.Results.Count > 3, "the file's structure");
            recorder.Focus(GuidePaletteArea(stage, recorder));
            await recorder.Hold(0.8);
            shell.Palette.CloseCommand.Execute(null);

            recorder.Beat("Changed your mind? The button beside Record puts the default back.",
                "Changed your mind? Open the page again. The button beside Record puts this command's default back, and Reset all does it for every command.");
            shell.OpenSettingsCommand.Execute(ShellViewModel.ShortcutsPage);
            await GuideWaitAsync(() => recorder.FindAll<KeyboardShortcutsPage>().Any(), "the page");
            page = recorder.Find<KeyboardShortcutsPage>();
            list = GuideRecorder.Named<ListBox>(page, "Keyboard shortcuts");
            recorder.Focus(GuideShortcutsArea(stage, page));
            await recorder.Hold(0.6);
            await recorder.Click(GuideShortcutButton(list, row, "Reset to the default shortcuts"), () => { shortcuts.ResetCommand.Execute(row); GuidePumpUntil(() => !row.IsChanged, 10, () => "the default"); }, 2);
        }
        finally
        {
            shell.Palette.CloseCommand.Execute(null);
            shortcuts.CancelRecording();
            shortcuts.Filter = "";
            await shell.Keymap.ChangeAsync(map => map.ResetAll());
            shell.CloseSettingsCommand.Execute(null);
            shell.SettingsPage = ShellViewModel.AppearancePage;
            await GuideCloseTabsAsync(stage);
        }
    }

    private static async Task RecordNestingAsync(GuideStage stage, GuideRecorder recorder)
    {
        var shell = stage.Shell;
        await GuideWorkAsync(stage);
        var explorer = shell.Explorer;
        XamlTuckPanes(stage, "Explorer", "FileGroups");
        await GuideCodeAsync(stage, "MainWindow.xaml");
        GuideNest(stage, FileNestingMode.Off);
        shell.Status = "Ready";
        await Idle();
        try
        {
            var pane = recorder.Find<SolutionExplorerPane>();
            recorder.Beat("Group related files",
                "Group related files. A window is two files on disk, and settings can be more. Solution Explorer can keep each one under the file it belongs to.");
            await recorder.Hold(2);

            recorder.Beat("With nesting off, every file has a row: MainWindow.xaml, then MainWindow.xaml.cs.",
                "With nesting off, every file has a row of its own: MainWindow dot zammel, and its code-behind right after it.");
            recorder.Focus(GuideExplorerArea(stage, pane));
            await recorder.PointAt(GuideHeader(GuideExplorerItem(recorder, "MainWindow.xaml.cs")), 1.6);

            recorder.Beat("Right-click the tree, and choose File nesting › As Visual Studio does.",
                "Right-click anywhere in the tree, choose File nesting, then As Visual Studio does.");
            await GuideTreeMenuAsync(stage, recorder, "Reports.cs", "File nesting", "As Visual Studio does", () => explorer.IsNestingAsVisualStudio);
            GuideHideOutside(stage);
            recorder.Focus(GuideExplorerArea(stage, pane));
            await recorder.Hold(1);

            recorder.Beat("MainWindow.xaml now holds its code-behind, and appsettings.json its Development settings.",
                "The list is shorter. Expand MainWindow dot zammel, and there is its code-behind. App settings holds the settings for development in the same way.");
            recorder.Focus(GuideExplorerArea(stage, pane));
            foreach (var name in new[] { "MainWindow.xaml", "appsettings.json" })
            {
                var item = GuideExplorerItem(recorder, name);
                await recorder.Click(Descendants<ToggleButton>(item).First(), () => { ((ExplorerNode)item.DataContext).IsExpanded = true; GuidePump(400); }, 1);
            }

            recorder.Beat("Also partial-class files puts Warehouse.Stock.cs under Warehouse.cs, too.",
                "The third choice, Also partial-class files, goes one further. Pick it in the command palette, and Warehouse dot Stock goes under Warehouse.");
            await GuidePaletteOpenAsync(recorder, shell.CommandPaletteCommand);
            await GuidePaletteTypeAsync(stage, recorder, "> file nesting", "File nesting: Also partial-class files", 1);
            await GuidePaletteChooseAsync(stage, recorder, "File nesting: Also partial-class files", () => explorer.IsNestingWithPartialFiles, weight: 0.3);
            GuideHideOutside(stage);
            recorder.Focus(GuideExplorerArea(stage, pane));
            var warehouse = GuideExplorerItem(recorder, "Warehouse.cs");
            await recorder.Click(Descendants<ToggleButton>(warehouse).First(), () => { ((ExplorerNode)warehouse.DataContext).IsExpanded = true; GuidePump(400); }, 1.4);

            recorder.Beat("The filter finds nested files as well: type stock.", "The filter above the tree finds nested files as well. Type stock, and each match shows with the file it is under.");
            recorder.Focus(GuideExplorerArea(stage, pane));
            var filter = Descendants<TextBox>(pane).First(box => box.IsVisible);
            await recorder.Type(filter, "stock", perFrame: 1);
            await GuideWaitAsync(() => explorer.IsFiltered, "the filter");
            await Task.Delay(500);
            GuideHideOutside(stage);
            await recorder.Hold(1.6);
            var clear = Descendants<Button>(pane).First(button => button.IsVisible && button.Command == explorer.ClearFilterCommand);
            await recorder.Click(clear, () => { explorer.ClearFilterCommand.Execute(null); GuidePump(600); GuideHideOutside(stage); GuideToolsEditor(stage).Focus(); GuidePump(200); }, 0.6);

            recorder.Beat("Show the active document, in the palette, selects the file you are editing.",
                "Lost the file you are editing? In the palette, choose show the active document. The tree opens the files above it, and selects it.");
            foreach (var node in explorer.Nodes.SelectMany(project => project.Children)) node.IsExpanded = false;
            await shell.OpenDocumentAsync(Path.Combine(stage.Practice, "OrderDesk", "MainWindow.xaml.cs"));
            await Task.Delay(1500);
            await recorder.Hold(0.6);
            await GuidePaletteOpenAsync(recorder, shell.CommandPaletteCommand);
            const string Show = "Solution Explorer: show the active document";
            await GuidePaletteTypeAsync(stage, recorder, "> active document", Show, 1);
            await GuidePaletteChooseAsync(stage, recorder, Show, () => explorer.SelectedNode?.Name == "MainWindow.xaml.cs", weight: 0.4);
            recorder.Focus(GuideExplorerArea(stage, pane));
            await recorder.Hold(1.6);

            recorder.Beat("The tree button turns nesting off and on. The files on disk never move.",
                "The first button above the tree turns nesting off, and on again. It only changes the list: no file on disk moves.");
            recorder.Focus(GuideExplorerArea(stage, pane));
            var toggle = Descendants<ToggleButton>(pane).First(button => button.IsVisible && (button.ToolTip as string)?.StartsWith("Nest related files", StringComparison.Ordinal) == true);
            await recorder.Click(toggle, () => { explorer.NestRelatedFiles = false; GuideHideOutside(stage); GuidePump(400); }, 1.4);
            await recorder.Click(toggle, () => { explorer.NestRelatedFiles = true; GuideHideOutside(stage); GuidePump(400); }, 1.4);
        }
        finally
        {
            explorer.ClearFilterCommand.Execute(null);
            GuideNest(stage, FileNestingMode.VisualStudio);
            await GuideCloseTabsAsync(stage);
        }
    }

    private static async Task RecordMarkdownAsync(GuideStage stage, GuideRecorder recorder)
    {
        var shell = stage.Shell;
        await GuideWorkAsync(stage);
        XamlTuckPanes(stage);
        await shell.OpenDocumentAsync(Path.Combine(stage.Practice, "OrderDesk", "Guide.md"));
        await Idle();
        var document = shell.ActiveDocument!;
        var preview = document.Preview!;
        preview.Choice = DocumentLayout.Source;
        shell.Status = "Ready";
        await Task.Delay(1500);
        try
        {
            recorder.Beat("Preview a Markdown guide",
                "Preview a Markdown guide. Read a Markdown file as the page it describes, and keep it in view while you write.");
            await recorder.Hold(2);

            recorder.Beat("Source, Split and Preview, above the file, choose what you see. Choose Split.",
                "Above the file are three choices: Source, Split and Preview. Choose Split, and the page opens beside its text.");
            var split = GuideViewChoice(recorder, "Split");
            recorder.Focus(split, 160);
            await recorder.Click(split, () =>
            {
                preview.Choice = DocumentLayout.Split;
                GuidePumpUntil(() => recorder.FindAll<MarkdownView>().Any() && Descendants<Image>(recorder.Find<MarkdownView>()).Any(image => image.Source is not null), 30, () => "the page and its picture");
                GuidePump(500);
                recorder.Focus((Rect?)null);
            }, 2);
            var view = recorder.Find<MarkdownView>();
            var editor = GuideToolsEditor(stage);

            recorder.Beat("The page has the headings, the list, links and code, and pictures from the project.",
                "The page has the headings, the list, the links and the code, and the picture from the project's Assets folder. A picture from the web would stay a link: opening a file never contacts another server.");
            recorder.Focus(GuideTopOf(GuideArea(stage, view)));
            await recorder.Hold(2.4);

            recorder.Beat("Edit the text, and the page follows, before you save.", "Edit the text, and the page follows, before you have even saved. Add a line to the list.");
            recorder.Focus(GuideCodeView(stage, 900));
            var line = editor.Document.GetLineByNumber(GuideLineOf(editor, "- Send an invoice"));
            await XamlTypeAsync(recorder, editor, line.EndOffset, 0, "\n- Print the **label**", perFrame: 2);
            await GuideWaitAsync(() => GuidePageText(view).Contains("Print the label", StringComparison.Ordinal), "the new line on the page");
            await Task.Delay(300);
            await recorder.Hold(0.5);
            recorder.Focus(GuideTopOf(GuideArea(stage, view)));
            await recorder.Hold(1.8);

            recorder.Beat("Scroll the text, and the page keeps pace.", "Scroll the text, and the page keeps pace with it, tables and notes included.");
            var end = Math.Max(0, editor.ExtentHeight - editor.ViewportHeight);
            const int Steps = 72;
            for (var step = 1; step <= Steps; step++)
            {
                // Slow at both ends, as a hand on the wheel is.
                var along = (double)step / Steps;
                editor.ScrollToVerticalOffset(end * along * along * (3 - 2 * along));
                await Idle();
                await recorder.Hold(1, "scroll");
            }
            await recorder.Hold(1.4);

            recorder.Beat("Double-click something on the page, and the caret goes to its text.",
                "It works the other way as well. Double-click something on the page, such as the Returns heading, and the caret goes to its line in the text.");
            var scroller = Descendants<ScrollViewer>(view).First();
            var returns = Descendants<FlowDocumentScrollViewer>(view).First().Document.Blocks.First(block => new TextRange(block.ContentStart, block.ContentEnd).Text.Trim() == "Returns");
            editor.ScrollToVerticalOffset(end * 0.6);
            await Task.Delay(400);
            using (var mark = GuidePageMark(scroller, returns.ContentStart, returns.ContentEnd))
                await recorder.DoubleClick(mark.Span, () =>
                {
                    view.ShowSourceAt(returns.ContentStart.GetCharacterRect(LogicalDirection.Forward).Top + 2);
                    GuidePump(500);
                }, 2);

            recorder.Beat("Links work: due dates goes to its heading, and OrderDesk.cs would open the file.",
                "Links work. This one goes to the Due dates heading, further down the page. A link to a file, such as OrderDesk dot C S, opens it in a tab.");
            editor.ScrollToHome();
            await Task.Delay(500);
            var link = GuideLink(view, "due dates");
            using (var mark = GuidePageMark(scroller, link.ContentStart, link.ContentEnd))
                await recorder.Click(mark.Span, () => { preview.Follow("#due-dates"); GuidePump(500); }, 1.8);

            recorder.Beat("Preview shows the page alone. Ctrl+Shift+V switches between it and the text.",
                "Choose Preview for the page alone, or press Control, Shift, V to switch between it and the text. The next Markdown file you open starts in the view you used last.");
            var alone = GuideViewChoice(recorder, "Preview");
            await recorder.Click(alone, () => { preview.Choice = DocumentLayout.Preview; GuidePump(700); preview.Follow("#top"); GuidePump(400); }, 2.6);
        }
        finally
        {
            preview.Choice = DocumentLayout.Source;
            await GuideCloseTabsAsync(stage);
        }
    }

    private static async Task RecordTablesAsync(GuideStage stage, GuideRecorder recorder)
    {
        var shell = stage.Shell;
        await GuideWorkAsync(stage);
        XamlTuckPanes(stage);
        await shell.OpenDocumentAsync(Path.Combine(stage.Practice, "OrderDesk", "Orders.csv"));
        await Idle();
        var document = shell.ActiveDocument!;
        var preview = document.Preview!;
        preview.Choice = DocumentLayout.Source;
        shell.Status = "Ready";
        await Task.Delay(1500);
        try
        {
            var editor = GuideToolsEditor(stage);
            recorder.Beat("Inspect CSV and TSV files",
                "Inspect CSV and TSV files. Read them as a table, with the text a click away for when something looks wrong.");
            await recorder.Hold(2);

            recorder.Beat("As text, the columns of Orders.csv don't line up, and some names hold commas.",
                "As text, the columns of Orders dot C S V don't line up, and names such as Harbour and Sons have commas of their own.");
            recorder.Focus(GuideCodeView(stage));
            await recorder.Hold(1.8);

            recorder.Beat("Choose Preview: a row per order, and numbers to the right.",
                "Choose Preview. Now each order is a row, the numbers are on the right, and the bar below counts 22 rows and 6 columns.");
            var choice = GuideViewChoice(recorder, "Preview");
            recorder.Focus(choice, 160);
            await recorder.Click(choice, () =>
            {
                preview.Choice = DocumentLayout.Preview;
                GuidePumpUntil(() => recorder.FindAll<TableView>().Any() && GuideTable(recorder).Items.Count > 20, 20, () => "the table");
                GuidePump(500);
                recorder.Focus((Rect?)null);
            }, 1);
            recorder.Focus(GuideTableArea(stage, recorder));
            await recorder.Hold(1.6);

            recorder.Beat("Quotes keep a comma inside a value: Harbour & Sons, Ltd is one cell.",
                "Quotes in the file keep a comma inside its value, so Harbour and Sons, Limited is one cell, not two.");
            recorder.Focus(GuideTableArea(stage, recorder));
            await recorder.PointAt(GuideCell(recorder, 0, "Customer"), 2);

            recorder.Beat("First row is a header is a guess you can correct, for a file without one.",
                "WpfStudio works out whether the first row names the columns. If it is wrong, clear First row is a header, and the columns are numbered instead.");
            var header = recorder.Find<CheckBox>(check => check.Content as string == "First row is a header");
            recorder.Focus((Rect?)null);
            await recorder.Click(header, () => { preview.HasHeader = false; GuidePump(500); }, 1.6);
            await recorder.Click(header, () => { preview.HasHeader = true; GuidePump(500); }, 0.6);

            recorder.Beat("1200 stands out among the totals. Choose Split, and double-click its row.",
                "In a table, a wrong value stands out: a total of 1200 among all these small orders. Choose Split, and double-click the row to go to its line.");
            var wrong = GuideRowOf(recorder, "225");
            recorder.Focus(GuideTableArea(stage, recorder));
            await recorder.PointAt(GuideCell(recorder, wrong, "Total"), 1);
            await recorder.Click(GuideViewChoice(recorder, "Split"), () => { preview.Choice = DocumentLayout.Split; GuidePump(900); recorder.Focus((Rect?)null); }, 0.8);
            wrong = GuideRowOf(recorder, "225");
            var cell = GuideCell(recorder, wrong, "Status");
            await recorder.DoubleClick(cell, () => { preview.ShowLine(((DelimitedRow)GuideTable(recorder).Items[wrong]!).Line); GuidePump(500); }, 1.4);

            recorder.Beat("The point is missing. Type 12.00, and the table shows it.", "The decimal point is missing. Type 12 point zero zero in the text, and the table shows it a moment later.");
            editor = GuideToolsEditor(stage);
            var at = editor.Text.IndexOf(",1200", StringComparison.Ordinal) + 1;
            recorder.Focus(GuideCodeView(stage, 900));
            await XamlTypeAsync(recorder, editor, at, 4, "12.00");
            await GuideWaitAsync(() => GuideCellText(recorder, GuideRowOf(recorder, "225"), 5) == "12.00", "the total in the table");
            await recorder.Hold(0.6);
            recorder.Focus(GuideTableArea(stage, recorder));
            await recorder.PointAt(GuideCell(recorder, GuideRowOf(recorder, "225"), "Total"), 1.8);

            recorder.Beat("A quote that is never closed gets a note under the table, with its line.",
                "The table also tells you when the file itself is broken. Delete the closing quote of the last Harbour and Sons, and a note names the line, and says that everything after it became one value. Undo, and the rows are back.");
            const string LastName = "\"Harbour & Sons, Ltd";
            // The last quoted value: a quote after it would close this one.
            var quote = editor.Text.LastIndexOf(LastName + "\"", StringComparison.Ordinal) + LastName.Length;
            editor.ScrollToLine(Math.Max(1, editor.Document.GetLineByOffset(quote).LineNumber - 4));
            recorder.Focus(GuideCodeView(stage, 900));
            using (var mark = XamlMark(editor, quote, 1)) await recorder.PointAt(mark.Span, 0.6);
            editor.Select(quote + 1, 0);
            editor.Document.Remove(quote, 1);
            await GuideWaitAsync(() => preview.Note.Length > 0, "the note");
            await recorder.Hold(0.6, "type");
            // The foot of the table, where the note is.
            var foot = GuideArea(stage, recorder.Find<TableView>());
            recorder.Focus(new Rect(foot.Left, foot.Bottom + 34 - 440, 800, 440));
            await recorder.Hold(2.2);
            editor.Undo();
            await GuideWaitAsync(() => preview.Note.Length == 0, "the note to go");
            await recorder.Hold(1, "click");

            recorder.Beat("Tab-separated files work the same way. Stock.tsv opens in the view you used last.",
                "Tab-separated files work the same way. Open Stock dot T S V, and it comes up in the view you used last. Files with semicolons or bars between their values are read too.");
            await shell.OpenDocumentAsync(Path.Combine(stage.Practice, "OrderDesk", "Stock.tsv"));
            await GuideWaitAsync(() => shell.ActiveDocument?.Preview?.Details.Contains("tabs", StringComparison.Ordinal) == true, "Stock.tsv");
            await Task.Delay(900);
            await recorder.Hold(2.4, "click");
        }
        finally
        {
            preview.Choice = DocumentLayout.Source;
            await GuideCloseTabsAsync(stage);
        }
    }

    private static async Task RecordPicturesAsync(GuideStage stage, GuideRecorder recorder)
    {
        var shell = stage.Shell;
        var project = await GuideWorkAsync(stage);
        var folder = Path.GetDirectoryName(project)!;
        XamlTuckPanes(stage, "Explorer", "FileGroups");
        if (!File.Exists(Path.Combine(folder, "bin", "Debug", "net10.0-windows", "CounterApp.dll")))
        {
            // Built, so the preview at the end finds the picture where its pack URI says.
            var built = await new Workspace.BuildService().RunAsync(new(project, BuildOperation.Build));
            if (built.ExitCode != 0) throw new InvalidOperationException("The practice project did not build.");
            await GuideWaitAsync(() => !shell.IsProjectModelRefreshing, "the project model");
        }
        GuideShowFiles(stage);
        // What the scene copies stays here: the clipboard of whoever records is left alone.
        var clipboard = new GuideClipboard();
        var field = typeof(ShellViewModel).GetField("_clipboard", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var before = field.GetValue(shell);
        field.SetValue(shell, clipboard);
        shell.Status = "Ready";
        await Idle();
        try
        {
            recorder.Beat("Inspect an image and its pack URI",
                "Inspect a picture, and put it in a view. WpfStudio opens pictures in tabs, and writes the zammel that shows them.");
            await recorder.Hold(1.6);

            recorder.Beat("Double-click logo.png under Assets. The bar shows its size, format and file size.",
                "Expand Assets, and double-click logo dot P N G. The bar above it has its size in pixels, its format, and how large the file is.");
            var assets = GuideExplorerItem(recorder, "Assets");
            var pane = recorder.Find<SolutionExplorerPane>();
            recorder.Focus(GuideExplorerArea(stage, pane));
            await recorder.Click(Descendants<ToggleButton>(assets).First(), () => { assets.IsExpanded = true; GuidePump(400); }, 0.6);
            await GuideOpenPictureAsync(stage, recorder, "logo.png");
            var image = recorder.Find<ImageDocumentView>();
            var picture = shell.Images.Active!;
            recorder.Focus(GuideTopOf(GuideArea(stage, image)));
            await recorder.Hold(1.6);

            recorder.Beat("Zoom with Ctrl+wheel or the buttons. Ctrl+1 is actual size, and Ctrl+0 fits the tab.",
                "Zoom in with Control and the mouse wheel, or with the buttons, down to single pixels. Control, 1 is the actual size, and Control, 0 fits the picture to the tab.");
            recorder.Focus(GuideArea(stage, image));
            var zoom = GuideRecorder.Named<Button>(image, "Zoom in");
            for (var step = 0; step < 5; step++) await recorder.Click(zoom, () => { picture.ZoomInCommand.Execute(null); GuidePump(150); }, 0.3);
            await recorder.Hold(0.8);
            var fit = GuideRecorder.Named<ToggleButton>(image, "Fit to the tab");
            await recorder.Click(fit, () => { picture.FitCommand.Execute(null); GuidePump(300); }, 1);

            recorder.Beat("An icon holds several sizes. Open orders.ico, and choose one from the list.",
                "An icon file holds the same picture in several sizes. Open orders dot I C O, and choose one from the list. At 16 pixels, see what is left of the tape.");
            await GuideOpenPictureAsync(stage, recorder, "orders.ico");
            image = recorder.Find<ImageDocumentView>();
            picture = shell.Images.Active!;
            var sizes = GuideRecorder.Named<ComboBox>(image, "Picture");
            var smallest = picture.Frames.OrderBy(frame => frame.Label.Length).ThenBy(frame => frame.Label, StringComparer.Ordinal).First();
            await GuideChooseAsync(recorder, sizes, smallest.Label, 0.6);
            for (var step = 0; step < 7; step++) picture.ZoomInCommand.Execute(null);
            await Idle();
            var paper = GuideArea(stage, Descendants<Image>(image).First(item => item.Name == "Picture"));
            recorder.Focus(new Rect(paper.Left + paper.Width / 2 - 364, paper.Top + paper.Height / 2 - 200, 728, 400));
            await recorder.Hold(1.8, "click");

            recorder.Beat("Back at logo.png, choose Quick look. The checkerboard is what shows through.",
                "Go back to the logo, and choose Quick look. It opens over the tab. The checkerboard shows through wherever the picture is transparent, and you can try it on dark and on light.");
            await GuideTabAsync(stage, recorder, "logo.png", () => shell.Images.Active?.Title == "logo.png");
            image = recorder.Find<ImageDocumentView>();
            var look = shell.QuickLook;
            await recorder.Click(GuideRecorder.Named<Button>(image, "Quick look"), () =>
            {
                shell.Images.Active!.ShowQuickLookCommand.Execute(null);
                GuidePumpUntil(() => look.IsOpen && look.Image is not null && recorder.FindAll<QuickLookOverlay>().Any(), 20, () => "Quick look");
                GuidePump(600);
                recorder.Focus((Rect?)null);
            }, 1.2);
            var overlay = recorder.Find<QuickLookOverlay>();
            await recorder.Click(GuideRecorder.Named<RadioButton>(overlay, "Dark background"), () => { look.IsDark = true; GuidePump(200); }, 0.8);
            await recorder.Click(GuideRecorder.Named<RadioButton>(overlay, "Light background"), () => { look.IsLight = true; GuidePump(200); }, 0.8);
            await recorder.Click(GuideRecorder.Named<RadioButton>(overlay, "Checkerboard background"), () => { look.IsCheckerboard = true; GuidePump(200); }, 0.4);

            recorder.Beat("Point at the picture to read a colour. A click copies it.",
                "Point at the picture, and the bar below reads the colour of that pixel. A click copies it, ready for a brush.");
            var shown = Descendants<Image>(overlay).First(item => item.Name == "Picture");
            await GuidePixelAsync(recorder, overlay, shown, 0.258, 0.312);
            // The foot of Quick look, where the colour is.
            recorder.Focus(new Rect(0, GuideRecorder.Height - 400, 728, 400));
            await recorder.Hold(1.6);

            recorder.Beat("Left and Right step through the pictures in the same folder.", "The left and right arrow keys step through the other pictures in the folder. Here are the parcel, and the stamp.");
            var next = GuideRecorder.Named<Button>(overlay, "Next picture");
            for (var step = 0; step < 3; step++)
            {
                var from = look.Path;
                await recorder.Click(next, () => { look.NextCommand.Execute(null); GuidePumpUntil(() => look.Path != from && !look.IsLoading && look.Image is not null, 20, () => "the next picture"); GuidePump(300); }, 0.9);
            }

            recorder.Beat("Go back to the logo, and choose Copy XAML: an Image element with its pack URI.",
                "Go back to the logo, and choose Copy zammel. Close Quick look, and the status bar shows what was copied: an Image element with the picture's pack U R I, the address zammel uses for a file in a project.");
            var previous = GuideRecorder.Named<Button>(overlay, "Previous picture");
            while (look.FileName != "logo.png")
            {
                var from = look.Path;
                look.PreviousCommand.Execute(null);
                await GuideWaitAsync(() => look.Path != from && !look.IsLoading && look.Image is not null, "the picture before");
            }
            await recorder.PointAt(previous, 0.5);
            var copy = Descendants<Button>(overlay).First(button => button.IsVisible && button.Content as string == "Copy XAML");
            await recorder.Click(copy, () => { look.CopyXamlCommand.Execute(null); GuidePump(200); }, 1);
            if (clipboard.Text is not { } markup || !markup.StartsWith("<Image ", StringComparison.Ordinal)) throw new InvalidOperationException("Copy XAML copied: " + clipboard.Text + "; " + shell.Status);
            look.CloseCommand.Execute(null);
            await Idle();
            // The status bar says what was copied.
            recorder.Focus(new Rect(0, GuideRecorder.Height - 400, 728, 400));
            await recorder.Hold(1.4, "click");

            recorder.Beat("Paste it into MainWindow.xaml, and press Shift+F7 to see it in the preview.",
                "Paste it into MainWindow dot zammel, above the buttons, and give it a row and a height. Press Shift, F7, and the preview shows the logo in the window.");
            var (document, editor) = await XamlPracticeAsync(stage, build: true);
            var after = editor.Document.GetLineByNumber(GuideLineOf(editor, "Text=\"{Binding Count}\""));
            recorder.Focus(GuideCodeView(stage, 1230));
            await recorder.Hold(0.5);
            var pasted = "\n        " + markup.Replace("<Image ", "<Image Grid.Row=\"1\" Height=\"70\" HorizontalAlignment=\"Right\" ", StringComparison.Ordinal);
            editor.Document.Insert(after.EndOffset, pasted);
            editor.Select(after.EndOffset + pasted.Length, 0);
            await recorder.Hold(1.4, "click");
            shell.ToggleSplitCommand.Execute(null);
            await GuideWaitAsync(() => document.Split is { HasLiveDesigner: true } && !shell.Designer.IsBusy && shell.Designer.IsCurrent, "the preview", 90);
            await Task.Delay(1000);
            recorder.Focus((Rect?)null);
            await recorder.Hold(2.6, "click");
            await XamlDiscardAsync(stage, document);
        }
        finally
        {
            field.SetValue(shell, before);
            if (shell.QuickLook.IsOpen) shell.QuickLook.CloseCommand.Execute(null);
            await GuideCloseTabsAsync(stage);
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>A clipboard of the scene's own.</summary>
    private sealed class GuideClipboard : IClipboardService
    {
        public string? Text { get; private set; }

        public bool TrySetText(string text)
        {
            Text = text;
            return true;
        }

        public string? TryGetText() => Text;
    }

    // ---- Shortcuts

    /// <summary>The top of the Keyboard shortcuts page: its search box and the first rows.</summary>
    private static Rect GuideShortcutsArea(GuideStage stage, KeyboardShortcutsPage page)
    {
        var area = GuideArea(stage, page);
        return new Rect(area.Left, area.Top, area.Width, Math.Min(area.Height, area.Width * 11 / 20));
    }

    private static Button GuideShortcutButton(ListBox list, KeymapRowViewModel row, string name) =>
        GuideRecorder.Named<Button>(GuideContainer(list, row), name);

    // ---- Solution Explorer

    private static void GuideNest(GuideStage stage, FileNestingMode mode)
    {
        stage.Shell.Explorer.NestingMode = mode;
        GuideShowFiles(stage);
    }

    /// <summary>The tree from its buttons down, as wide as the pane and some of the editor beside it.</summary>
    private static Rect GuideExplorerArea(GuideStage stage, SolutionExplorerPane pane)
    {
        var area = GuideArea(stage, pane);
        return new Rect(0, Math.Max(0, area.Top - 34), 1100, 605);
    }

    /// <summary>Right-clicks a file in the tree and chooses an item of a submenu.</summary>
    private static async Task GuideTreeMenuAsync(GuideStage stage, GuideRecorder recorder, string file, string submenu, string choice, Func<bool> done)
    {
        var item = GuideExplorerItem(recorder, file);
        var tree = GuideAncestor<TreeView>(item);
        ((ExplorerNode)item.DataContext).IsSelected = true;
        recorder.Focus((Rect?)null);
        var header = GuideHeader(item);
        var menu = tree.ContextMenu!;
        await recorder.Click(header, () =>
        {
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
        var parent = recorder.Find<MenuItem>(entry => entry.Header as string == submenu && ItemsControl.ItemsControlFromItemContainer(entry) == menu);
        await recorder.Click(parent, () => { parent.IsSubmenuOpen = true; GuidePump(300); }, 0.5);
        var entry = recorder.Find<MenuItem>(entry => entry.Header as string == choice && ItemsControl.ItemsControlFromItemContainer(entry) == parent);
        await recorder.Click(entry, () =>
        {
            GuideInvoke(entry, wait: 0);
            parent.IsSubmenuOpen = false;
            menu.IsOpen = false;
            GuidePumpUntil(done, 10, () => choice);
            GuideHideOutside(stage);
            GuidePump(500);
        }, 0.8);
    }

    private static async Task GuideOpenPictureAsync(GuideStage stage, GuideRecorder recorder, string name)
    {
        var item = GuideExplorerItem(recorder, name);
        await recorder.DoubleClick(GuideHeader(item), () =>
        {
            stage.Shell.OpenNodeCommand.Execute(item.DataContext);
            GuidePumpUntil(() => stage.Shell.Images.Active is { Image: not null } active && active.Title == name, 20, () => name);
            GuidePump(500);
            recorder.Focus((Rect?)null);
        }, 1);
    }

    // ---- Views of a file

    /// <summary>Source, Split or Preview, above a file that has a view of its own.</summary>
    private static RadioButton GuideViewChoice(GuideRecorder recorder, string name) =>
        recorder.Find<RadioButton>(button => button.Content as string == name && button.DataContext is DocumentPreviewViewModel);

    /// <summary>The top of an area, in the video's shape.</summary>
    private static Rect GuideTopOf(Rect area) => new(area.Left, Math.Max(0, area.Top - 40), area.Width, Math.Min(area.Height + 40, area.Width * 11 / 20));

    private static string GuidePageText(MarkdownView view)
    {
        var page = Descendants<FlowDocumentScrollViewer>(view).First().Document;
        return new TextRange(page.ContentStart, page.ContentEnd).Text;
    }

    /// <summary>An empty element over some of the page's text, where the pointer can go.</summary>
    private static XamlTextMark GuidePageMark(ScrollViewer scroller, TextPointer from, TextPointer to)
    {
        var start = from.GetCharacterRect(LogicalDirection.Forward);
        var end = to.GetCharacterRect(LogicalDirection.Backward);
        var mark = new XamlTextMark(scroller, Rect.Union(start, end));
        AdornerLayer.GetAdornerLayer(scroller)!.Add(mark);
        mark.UpdateLayout();
        return mark;
    }

    private static Hyperlink GuideLink(MarkdownView view, string text)
    {
        var page = Descendants<FlowDocumentScrollViewer>(view).First().Document;
        for (var at = page.ContentStart; at is not null; at = at.GetNextContextPosition(LogicalDirection.Forward))
            if (at.Parent is Hyperlink link && new TextRange(link.ContentStart, link.ContentEnd).Text == text) return link;
        throw new InvalidOperationException($"The page has no link '{text}'.");
    }

    private static DataGrid GuideTable(GuideRecorder recorder) => GuideRecorder.Named<DataGrid>(recorder.Find<TableView>(), "Table");

    private static Rect GuideTableArea(GuideStage stage, GuideRecorder recorder)
    {
        var table = GuideArea(stage, recorder.Find<TableView>());
        return new Rect(table.Left, table.Top - 30, Math.Min(table.Width, 1080), Math.Min(table.Height + 60, 594));
    }

    /// <summary>The row whose first value is <paramref name="first"/>, by its place in the table.</summary>
    private static int GuideRowOf(GuideRecorder recorder, string first)
    {
        var rows = GuideTable(recorder).Items.OfType<DelimitedRow>().ToList();
        return rows.FindIndex(row => row[0] == first);
    }

    private static string GuideCellText(GuideRecorder recorder, int row, int column) => row < 0 ? "" : ((DelimitedRow)GuideTable(recorder).Items[row]!)[column];

    private static DataGridCell GuideCell(GuideRecorder recorder, int row, string column)
    {
        var table = GuideTable(recorder);
        table.ScrollIntoView(table.Items[row]!);
        table.UpdateLayout();
        var container = (DataGridRow)table.ItemContainerGenerator.ContainerFromIndex(row);
        return Descendants<DataGridCell>(container).First(cell => cell.Column.Header as string == column);
    }

    /// <summary>Points at a pixel of the picture in Quick look, which reads its colour as it does under the mouse.</summary>
    private static async Task GuidePixelAsync(GuideRecorder recorder, QuickLookOverlay overlay, Image picture, double x, double y)
    {
        var at = new Point(picture.ActualWidth * x, picture.ActualHeight * y);
        var mark = new XamlTextMark(picture, new Rect(at.X, at.Y, 1, 1));
        AdornerLayer.GetAdornerLayer(picture)!.Add(mark);
        mark.UpdateLayout();
        using (mark)
        {
            typeof(QuickLookOverlay).GetMethod("ShowPixel", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(overlay, [at]);
            await recorder.PointAt(mark.Span, 0.8);
        }
    }
}
