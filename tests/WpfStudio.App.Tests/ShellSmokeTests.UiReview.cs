using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AvalonDock;
using WpfStudio.App.Behaviors;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;
using WpfStudio.App.Views.Shell;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.App.Tests;

/// <summary>
/// Walks through the shell's overlays, settings pages and panes instead of checking it, when WPFSTUDIO_TEST_UI_REVIEW names a
/// solution or project to open. For each it writes how long the UI thread was held by opening it, a picture, and every text that
/// does not fit where it is shown, to artifacts/ui-review. WPFSTUDIO_TEST_UI_REVIEW_SIZE sets the window's size (1480x940) and
/// WPFSTUDIO_TEST_UI_REVIEW_ONLY picks steps by a part of their name, and WPFSTUDIO_TEST_UI_REVIEW_THEME=Light the light theme. With WPFSTUDIO_TEST_UI_REVIEW_PAUSE_SECONDS it waits first, and
/// writes its process id to process.txt for a profiler; with WPFSTUDIO_TEST_UI_REVIEW_IDLE_SECONDS it does so at the end, with the
/// solution open.
/// </summary>
public sealed partial class ShellSmokeTests
{
    /// <param name="Ready">What is loaded in the background and has to be there before the picture is taken.</param>
    private sealed record ReviewStep(string Name, Action Open, Action Close, Func<bool>? Ready = null);

    /// <param name="Reason">"trimmed" ends in an ellipsis, "cut" is wider or taller than what shows it.</param>
    private sealed record UnfitText(string Text, string Reason, double Missing, bool HasToolTip, string Place);

    private async Task ReviewUiAsync(string root, MainWindow window, DockingManager manager, ShellViewModel shell, string workspace)
    {
        var size = (Environment.GetEnvironmentVariable("WPFSTUDIO_TEST_UI_REVIEW_SIZE") ?? "1480x940").Split('x');
        window.Width = double.Parse(size[0], CultureInfo.InvariantCulture);
        window.Height = double.Parse(size[1], CultureInfo.InvariantCulture);
        var folder = Path.Combine(root, "artifacts", "ui-review", string.Join('x', size));
        Directory.CreateDirectory(folder);
        if (Environment.GetEnvironmentVariable("WPFSTUDIO_TEST_UI_REVIEW_THEME") is { Length: > 0 } theme) shell.SetThemeCommand.Execute(theme);
        var wanted = (Environment.GetEnvironmentVariable("WPFSTUDIO_TEST_UI_REVIEW_ONLY") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var report = new StringBuilder();
        await Idle();
        // Time for a profiler to attach to this process before anything is opened.
        if (int.TryParse(Environment.GetEnvironmentVariable("WPFSTUDIO_TEST_UI_REVIEW_PAUSE_SECONDS"), out var pause))
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "process.txt"), Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            await Task.Delay(TimeSpan.FromSeconds(pause));
        }

        async Task RunAsync(ReviewStep step, string suffix = "")
        {
            if (wanted.Length > 0 && !wanted.Any(part => step.Name.Contains(part, StringComparison.OrdinalIgnoreCase))) return;
            await SettleReviewAsync();
            var allocated = GC.GetTotalAllocatedBytes();
            var clock = Stopwatch.StartNew();
            step.Open();
            var command = clock.Elapsed;
            // The delay a key press would meet: Loaded is the lowest priority that runs before waiting input.
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            var first = clock.Elapsed;
            await Idle();
            var idle = clock.Elapsed;
            var megabytes = (GC.GetTotalAllocatedBytes() - allocated) / 1048576.0;
            for (int waited = 0; step.Ready?.Invoke() == false && waited < 200; waited++) await Task.Delay(50);
            var ready = clock.Elapsed;
            await SettleReviewAsync();
            var name = step.Name + suffix;
            var popups = OpenPopups();
            ScreenshotWith(popups, (FrameworkElement)window.Content, Path.Combine(folder, FileName(name) + ".png"));
            var unfit = suffix.Length > 0 ? [] : popups.Prepend((FrameworkElement)window.Content).SelectMany(UnfitTexts).ToArray();
            var line = $"{name,-44} command {command.TotalMilliseconds,6:N0} ms · responsive {first.TotalMilliseconds,6:N0} ms · idle {idle.TotalMilliseconds,6:N0} ms · {megabytes,6:N1} MB" + (step.Ready is null ? "" : $" · ready {ready.TotalMilliseconds,6:N0} ms");
            output.WriteLine(line);
            report.AppendLine(line);
            foreach (var text in unfit) report.AppendLine($"    {text.Reason,-7} {text.Missing,4:N0} px {(text.HasToolTip ? "tip" : "   ")} \"{text.Text}\"  in {text.Place}");
            step.Close();
            await Idle();
            await File.WriteAllTextAsync(Path.Combine(folder, "report.txt"), report.ToString());
        }

        static string FileName(string name) => string.Concat(name.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-'));

        // Before anything is open: what a first look at About and the settings costs.
        await RunAsync(new("Start page", () => { }, () => { }));
        await RunAsync(new("About", () => shell.ShowAboutCommand.Execute(null), () => shell.CloseAboutCommand.Execute(null)));
        await RunAsync(new("About", () => shell.ShowAboutCommand.Execute(null), () => shell.CloseAboutCommand.Execute(null)), " again");
        await RunAsync(new("What's new", () => shell.ShowWhatsNewCommand.Execute(null), () => shell.CloseAboutCommand.Execute(null)));
        await RunAsync(new("What's new", () => shell.ShowWhatsNewCommand.Execute(null), () => shell.CloseAboutCommand.Execute(null)), " again");
        string[] pages = [ShellViewModel.AppearancePage, ShellViewModel.EditorPage, ShellViewModel.IntelligencePage, ShellViewModel.FilesPage, ShellViewModel.DebuggingPage,
            ShellViewModel.SymbolsPage, ShellViewModel.NetworkPage, ShellViewModel.AgentsPage, ShellViewModel.McpServerPage, ShellViewModel.McpAccessPage, ShellViewModel.McpToolsPage,
            ShellViewModel.McpActivityPage, ShellViewModel.ExperimentalPage, ShellViewModel.ShortcutsPage];
        foreach (var page in pages)
            await RunAsync(new("Settings " + page, () => shell.OpenSettingsCommand.Execute(page), () => shell.CloseSettingsCommand.Execute(null),
                () => page != ShellViewModel.McpToolsPage || shell.Agents.Providers.Count > 0));
        await RunAsync(new("Settings " + pages[0], () => shell.OpenSettingsCommand.Execute(pages[0]), () => shell.CloseSettingsCommand.Execute(null)), " again");
        await RunAsync(new("Settings " + pages[^1], () => shell.OpenSettingsCommand.Execute(pages[^1]), () => shell.CloseSettingsCommand.Execute(null)), " again");

        // "none" stops before a solution is opened.
        if (workspace == "none") return;
        await LoadSettledWorkspaceAsync(shell, workspace);
        foreach (var file in (Environment.GetEnvironmentVariable("WPFSTUDIO_TEST_UI_REVIEW_FILES") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries)) await shell.OpenDocumentAsync(file);
        await SettleReviewAsync(3000);

        await RunAsync(new("Workspace", () => { }, () => { }));
        // The Start page is a document that comes by itself when no other is open.
        foreach (var id in Workbenches.All.Where(id => id != Workbenches.Welcome))
        {
            await RunAsync(new("Pane " + id, () => shell.ShowToolCommand.Execute(id), () => { }));
            await RunAsync(new("Pane " + id, () => shell.ShowToolCommand.Execute(id), () => { }), " again");
        }
        foreach (var step in ReviewOverlays(window, shell)) await RunAsync(step);
        output.WriteLine(Path.Combine(folder, "report.txt"));

        // What the open solution costs while nobody touches it, for a profiler or a look at the processor time.
        if (int.TryParse(Environment.GetEnvironmentVariable("WPFSTUDIO_TEST_UI_REVIEW_IDLE_SECONDS"), out var idleSeconds))
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "process.txt"), Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            await Task.Delay(TimeSpan.FromSeconds(idleSeconds));
        }
    }

    private static TreeView ShowExplorerTree(Window window, ShellViewModel shell)
    {
        shell.ShowToolCommand.Execute(Workbenches.Explorer);
        // Behind another tab of its pane the tree is not in the window yet.
        window.UpdateLayout();
        return Descendants<TreeView>(window).First(item => item.Name == "ExplorerTree");
    }

    /// <summary>Presses rows of Solution Explorer with Shift and Ctrl held, as a hand would, and checks what the tree then has.</summary>
    private static void SelectSeveralFiles(Window window, ShellViewModel shell)
    {
        var tree = ShowExplorerTree(window, shell);
        var explorer = shell.Explorer;
        var steps = StepsToFiles(explorer.Nodes) ?? throw new InvalidOperationException("No project here has four files beside each other.");
        tree.UpdateLayout();
        var files = steps[^1].Children.Where(child => child.Kind == ExplorerNodeKind.File).Take(4).ToArray();
        Press(files[0], ModifierKeys.None);
        TreeRows.RowOf(tree, [.. steps, files[0]])!.Focus();
        Press(files[2], ModifierKeys.Shift);
        Assert.Equal(files.Take(3), explorer.SelectedNodes);
        Assert.Same(files[2], tree.SelectedItem);
        Assert.True(ExplorerMarks.Key(tree, explorer, Key.Down, ModifierKeys.Shift));
        Assert.Equal(files, explorer.SelectedNodes);
        Press(files[1], ModifierKeys.Control);
        ExplorerMarks.Release(explorer, files[1], ModifierKeys.Control);
        Assert.Equal([files[0], files[2], files[3]], explorer.SelectedNodes);
        Assert.True(files[0].IsMarked && !files[1].IsMarked && !files[1].IsSelected);

        void Press(ExplorerNode node, ModifierKeys modifiers) =>
            ExplorerMarks.Press(tree, explorer, TreeRows.RowOf(tree, [.. steps, node])!, node, modifiers);

        static IReadOnlyList<ExplorerNode>? StepsToFiles(IEnumerable<ExplorerNode> nodes)
        {
            foreach (var node in nodes.Where(node => node.Kind is not (ExplorerNodeKind.File or ExplorerNodeKind.Dependencies)))
            {
                node.IsExpanded = true;
                if (node.Children.Count(child => child.Kind == ExplorerNodeKind.File) >= 4) return [node];
                if (StepsToFiles(node.Children) is { } rest) return [node, .. rest];
                node.IsExpanded = false;
            }
            return null;
        }
    }

    /// <summary>Clicks two files of the first project in Solution Explorer, one after the other.</summary>
    private static async Task PreviewFromTheTreeAsync(MainWindow window, ShellViewModel shell)
    {
        var tree = ShowExplorerTree(window, shell);
        shell.Explorer.Nodes[0].IsExpanded = true;
        await Idle();
        foreach (var node in shell.Explorer.Nodes[0].Children.Where(child => child.Kind == ExplorerNodeKind.File).Take(2))
        {
            node.IsSelected = true;
            await Idle();
            await TreeClicks.ClickAsync(tree, Descendants<TreeViewItem>(tree).First(row => ReferenceEquals(row.DataContext, node)));
        }
    }

    /// <summary>Shows values in the first C# file as if the program had stopped halfway down it, one of them pinned. No debugger runs.</summary>
    private static async Task PauseInTheCodeAsync(ShellViewModel shell)
    {
        if (shell.Documents.FirstOrDefault(document => document.IsCSharp) is not { } document) return;
        shell.ActiveDocument = document;
        var lines = document.State.Content.Split('\n');
        int line = Array.FindLastIndex(lines, lines.Length / 2, text => text.TrimStart().StartsWith("var ", StringComparison.Ordinal));
        if (line < 0) return;
        var names = lines[Math.Max(0, line - 20)..(line + 1)].Select(text => text.Trim().Split(' ')).Where(words => words is ["var", _, "=", ..]).Select(words => words[1]).ToArray();
        shell.DebugInlineReader = (_, _) => Task.FromResult<DebugInlineFrameValues?>(new(1, [.. names.Select(name => new DapVariable(name, "{Count = 3}", "", 0))], []));
        shell.PinnedReader = (_, expressions, _) => Task.FromResult<IReadOnlyDictionary<string, string>?>(expressions.ToDictionary(expression => expression, _ => "3"));
        await shell.Debugger.TogglePinAsync(document.State.Path, line + 1, names[^1] + ".Count");
        shell.Debugger.IsStopped = true;
        shell.Debugger.SelectedFrame = new DebugFrame(1, "Review", document.State.Path, line + 2);
    }

    private static async Task SearchTwiceAsync(ShellViewModel shell)
    {
        foreach (var query in new[] { "Window", "Count" })
        {
            shell.SearchQuery = query;
            await shell.SearchCommand.ExecuteAsync(null);
        }
    }

    private static void ShowBreakpoints(ShellViewModel shell)
    {
        ShowValues(shell, 2);
        var breakpoints = shell.Debugger.Breakpoints;
        breakpoints.Add(new() { Path = @"C:\src\Shop\Orders\Services\OrderService.cs", Line = 42, Status = "Bound" });
        breakpoints.Add(new() { Path = @"C:\src\Shop\Orders\Services\OrderService.cs", Line = 57, Condition = "order.Total > 100 && notify", HitCondition = "%5", Status = "Bound" });
        breakpoints.Add(new() { Path = @"C:\src\Shop\Program.cs", Line = 12, LogMessage = "Started with {args.Length} arguments", Enabled = false });
    }

    /// <summary>Fills the debugger's lists as a program does that was stepped once.</summary>
    private static void ShowValues(ShellViewModel shell, int tab)
    {
        var debugger = shell.Debugger;
        shell.ShowToolCommand.Execute("Debugger");
        debugger.SelectedTab = tab;
        if (debugger.Threads.Count > 0) return;
        debugger.Threads.Add(new DebugThread(7, "Main Thread"));
        debugger.Frames.Add(new DebugFrame(1, "Shop.Orders.OrderService.Place(Order order, bool notify)", @"C:\src\Shop\OrderService.cs", 42));
        foreach (var name in new[] { "ButtonBase.OnClick()", "ButtonBase.OnMouseLeftButtonUp(MouseButtonEventArgs e)", "UIElement.RaiseEventImpl(DependencyObject sender, RoutedEventArgs args)" })
            debugger.Frames.Add(new DebugFrame(10 + debugger.Frames.Count, "System.Windows." + name, null, 0));
        debugger.Frames.Add(new DebugFrame(2, "Shop.Program.Main(string[] args)", @"C:\src\Shop\Program.cs", 12));
        // The list is made again when this changes.
        debugger.ShowExternalCode = true;
        debugger.ShowExternalCode = false;
        debugger.SelectedThread = debugger.Threads[0];
        debugger.SelectedFrame = debugger.Frames[0];
        foreach (var (rows, extra) in new[] { (debugger.Locals, "notify"), (debugger.Watches, "order.Lines.Count") })
        {
            DebugValueRows.Show(rows, Values(1, extra));
            rows[1].IsExpanded = true;
            DebugValueRows.Show(rows, Values(2, extra));
        }
    }

    private static DebugVariableViewModel[] Values(int stop, string last)
    {
        DebugVariableViewModel Value(string name, string value, string type, params Func<DebugVariableViewModel>[] members) =>
            new(name, value, type, members.Length, _ => Task.FromResult<IReadOnlyList<DebugVariableViewModel>>([.. members.Select(member => member())]))
            {
                ReadAt = stop,
                Assign = _ => Task.FromResult("")
            };
        return
        [
            Value("this", "{Shop.Orders.OrderService}", "Shop.Orders.OrderService", () => Value("_clock", "{System.TimeProvider}", "System.TimeProvider")),
            Value("order", "{Shop.Orders.Order}", "Shop.Orders.Order", () => Value("Customer", "\"Contoso Ltd., 4567 Main Street, a name and an address that are longer than the column they are in\"", "string"),
                () => Value("Total", stop == 1 ? "0" : "129.90", "decimal"), () => Value("Lines", "Count = 3", "System.Collections.Generic.List<Shop.Orders.OrderLine>", () => Value("[0]", "{Shop.Orders.OrderLine}", "Shop.Orders.OrderLine"))),
            Value("attempts", stop.ToString(CultureInfo.InvariantCulture), "int"),
            Value(last, "true", "bool"),
        ];
    }

    private static async Task ShowIntermediateLanguageAsync(ShellViewModel shell, double place)
    {
        if (shell.Documents.FirstOrDefault(tab => tab.IsCSharp) is not { } file) return;
        await shell.OpenDocumentAsync(file.State.Path);
        file.State.CaretOffset = (int)(file.State.Content.Length * place);
        await shell.ShowIntermediateLanguageCommand.ExecuteAsync(null);
    }

    private static string ProblemsFile => Path.Combine(Path.GetTempPath(), "WpfStudio-Prices.cs");
    /// <summary>Opens a file outside the solution, with a problem of each kind in it.</summary>
    private static async Task ShowProblemsAsync(ShellViewModel shell)
    {
        const string code = """
            using System.Text;

            // TODO: read the recieved rates from the settings.
            /* HACK: until the service answers. */
            class Prices
            {
                int Total(int[] items)
                {
                    var count = itms.Length;
                    string text = 5;
                    return items.Length;
                }
            }

            """;
        string path = ProblemsFile;
        shell.Editor.CheckSpelling = true;
        await File.WriteAllTextAsync(path, code);
        await shell.OpenDocumentAsync(path);
        foreach (var (word, severity) in new[] { ("using System.Text;", "Info"), ("itms", "Error"), ("5", "Error"), ("count", "Warning"), ("Total", "Info") })
            shell.ActiveDocument!.Diagnostics.Add(new("CS0103", "A problem with " + word, severity, path, 1, 1, code.IndexOf(word, StringComparison.Ordinal), word.Length, ProjectName: "Shop"));
    }

    private static async Task ShowDeletedFileAsync(ShellViewModel shell)
    {
        await ShowProblemsAsync(shell);
        File.Delete(ProblemsFile);
        // The watcher tells the shell a moment after.
        await UntilAsync(() => shell.ExternalChanges.HasChanges, "the notice about the deleted file");
    }

    /// <summary>What the open popups, menus and flyouts show. Each has a window of its own, which a picture of the main one leaves out.</summary>
    private static FrameworkElement[] OpenPopups() =>
    [
        .. PresentationSource.CurrentSources.OfType<HwndSource>()
            .Select(source => source.RootVisual)
            .OfType<FrameworkElement>()
            .Where(root => root is not Window && root.IsVisible && root.ActualWidth >= 1 && root.ActualHeight >= 1)
    ];

    private static void ScreenshotWith(FrameworkElement[] popups, FrameworkElement content, string path)
    {
        if (popups.Length == 0)
        {
            Screenshot(content, path);
            return;
        }
        content.UpdateLayout();
        var scale = VisualTreeHelper.GetDpi(content);
        var origin = content.PointToScreen(default);
        var bounds = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawImage(Render(content), bounds);
            foreach (var popup in popups)
            {
                var place = popup.PointToScreen(default) - origin;
                context.DrawImage(Render(popup), new Rect(place.X / scale.DpiScaleX, place.Y / scale.DpiScaleY, Math.Ceiling(popup.ActualWidth), Math.Ceiling(popup.ActualHeight)));
            }
        }
        var bitmap = new RenderTargetBitmap((int)bounds.Width, (int)bounds.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        using var stream = File.Create(path);
        encoder.Save(stream);

        static RenderTargetBitmap Render(FrameworkElement element)
        {
            var image = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            image.Render(element);
            return image;
        }
    }

    private static IEnumerable<ReviewStep> ReviewOverlays(MainWindow window, ShellViewModel shell)
    {
        ReviewStep Step(string name, ICommand open, object? parameter = null) => new(name, () => { if (open.CanExecute(parameter)) open.Execute(parameter); }, () => EscapeOverlays(window),
            // What an overlay reads once it is open is part of its picture.
            () => !Descendants<TextBlock>(window).Any(block => block.IsVisible && block.Text.StartsWith("Reading ", StringComparison.Ordinal) && block.Text.EndsWith('…')));
        // What is done all day long. The second time is the one that counts: nothing is made for the first time then.
        foreach (string time in new[] { "", " again" })
        {
            foreach (var (tab, number) in shell.Documents.Select((tab, index) => (tab, index + 1)).ToArray())
                yield return new($"Tab {number} {tab.FileName}{time}", () => shell.OpenDocumentAsync(tab.State.Path).Forget(_ => { }), () => { });
            yield return new("Tab folded" + time, () => shell.ActiveDocument?.Fold(FoldScope.Bodies), () => shell.ActiveDocument?.Fold(FoldScope.Nothing));
            yield return new("Tab other theme" + time, () => shell.ToggleThemeCommand.Execute(null), () => { });
        }
        // Compiles the whole project of the first C# file; a second member of it is there at once.
        foreach (var (time, member) in new[] { ("", 0.3), (" again", 0.6) })
            yield return new("Show IL" + time, () => _ = ShowIntermediateLanguageAsync(shell, member), () => shell.CloseActiveCommand.Execute(null),
                () => shell.ActiveDocument?.FileName.EndsWith(".il", StringComparison.Ordinal) == true);
        yield return new("Uses of a name", () =>
        {
            if (shell.Documents.FirstOrDefault(document => document.IsCSharp) is not { } document) return;
            shell.ActiveDocument = document;
            // A field that is written somewhere, so that both kinds of mark are in the picture.
            var written = System.Text.RegularExpressions.Regex.Match(document.State.Content, @"(?<=^\s+)_\w+(?= = (true|false);)", System.Text.RegularExpressions.RegexOptions.Multiline);
            if (written.Success) document.Navigate(written.Index);
        }, () => { }, () => Descendants<EditorSurface>(window).Any(editor => editor.IsVisible && editor.Uses.Shown.Count > 1));
        yield return new("Declarations", () =>
        {
            if (shell.Documents.FirstOrDefault(document => document.IsCSharp) is not { } document || Descendants<EditorSurface>(window).FirstOrDefault(editor => editor.IsVisible) is not { } editor) return;
            // One with hints of its own, and a selection and matches on lines that have references above them.
            int hinted = document.State.Content.IndexOf("Changed(bool value) { foreach (var ", StringComparison.Ordinal);
            if (hinted < 0) return;
            document.Navigate(hinted);
            var line = editor.Document.GetLineByOffset(hinted);
            editor.Select(hinted, "Changed".Length);
            editor.ShowReplace();
            editor.FindPanel.SearchPattern = "document";
            editor.Select(line.Offset + 13, 20);
        }, () =>
        {
            foreach (var editor in Descendants<EditorSurface>(window)) editor.FindPanel.Close();
        });
        yield return new("Paused in the code", () => PauseInTheCodeAsync(shell).Forget(_ => { }), () =>
        {
            shell.Debugger.IsStopped = false;
            shell.Debugger.ClearPinnedCommand.Execute(null);
            shell.DebugInlineReader = null;
            shell.PinnedReader = null;
        }, () => shell.ActiveDocument?.DebugInlineNotes is { Count: > 0 });
        yield return new("Values of a stop", () => ShowValues(shell, 0), () =>
        {
        });
        yield return new("Folder view", () =>
        {
            shell.ShowToolCommand.Execute(Workbenches.Explorer);
            shell.Explorer.ShowsFolder = true;
        }, () => shell.Explorer.ShowsFolder = false);
        yield return new("Several files selected", () => SelectSeveralFiles(window, shell), shell.Explorer.ForgetSeveral);
        yield return new("Menu of several files", () =>
        {
            SelectSeveralFiles(window, shell);
            var pane = Descendants<SolutionExplorerPane>(window).First();
            var menu = (ContextMenu)pane.FindResource("SeveralMenu");
            menu.PlacementTarget = Descendants<TreeView>(pane).First(item => item.Name == "ExplorerTree");
            menu.Placement = PlacementMode.Center;
            menu.IsOpen = true;
        }, () =>
        {
            ((ContextMenu)Descendants<SolutionExplorerPane>(window).First().FindResource("SeveralMenu")).IsOpen = false;
            shell.Explorer.ForgetSeveral();
        });
        yield return new("Search results", () => SearchTwiceAsync(shell).Forget(_ => { }), () => { }, () => shell.HasEarlierResults && !shell.IsSearching);
        yield return new("Breakpoints", () => ShowBreakpoints(shell), () => shell.Debugger.Breakpoints.Clear());
        yield return new("Breakpoints before the first", () => ShowValues(shell, 2), () => { });
        yield return new("Watches of a stop", () => ShowValues(shell, 1), () =>
        {
            shell.Debugger.Threads.Clear();
            shell.Debugger.Frames.Clear();
            shell.Debugger.Locals.Clear();
            shell.Debugger.Watches.Clear();
            shell.Debugger.SelectedTab = 0;
        });
        yield return new("Pane enlarged", () => shell.TogglePaneRoomCommand.Execute(null), () => shell.TogglePaneRoomCommand.Execute(null));
        yield return new("Full screen", () => shell.IsFullScreen = true, () => shell.IsFullScreen = false);
        yield return new("Tool panes away", () => shell.ToggleToolPanesCommand.Execute(null), () => shell.ToggleToolPanesCommand.Execute(null));
        yield return new("Find in selection", () =>
        {
            if (Descendants<EditorSurface>(window).FirstOrDefault(editor => editor.IsVisible) is not { } editor) return;
            var document = editor.Document;
            int first = document.GetLineByNumber(Math.Min(3, document.LineCount)).Offset, last = document.GetLineByNumber(Math.Min(12, document.LineCount)).EndOffset;
            editor.Select(first, last - first);
            editor.ShowReplace();
            editor.FindPanel.SearchPattern = "using";
        }, () =>
        {
            foreach (var editor in Descendants<EditorSurface>(window)) editor.FindPanel.Close();
        });
        yield return new("Preview tab", () =>
        {
            shell.Editor.PreviewOnClick = true;
            PreviewFromTheTreeAsync(window, shell).Forget(_ => { });
        }, () => shell.Editor.PreviewOnClick = false);
        yield return new("Problems in the code", () =>
        {
            shell.Editor.ShowProblemsInLines = true;
            ShowProblemsAsync(shell).Forget(_ => { });
        }, () =>
        {
            shell.Editor.ShowProblemsInLines = false;
            // Deleted while it is open, it would leave a notice above every later picture.
            shell.CloseActiveCommand.Execute(null);
            File.Delete(ProblemsFile);
        });
        yield return new("Second view below", () =>
        {
            shell.SplitEditorCommand.Execute(SecondView.Below);
            window.UpdateLayout();
            // The second view is somewhere else in the file.
            if (Descendants<EditorSplitView>(window).FirstOrDefault(split => split.IsVisible)?.Second is not { } second) return;
            second.Focus();
            second.ScrollToLine(second.Document.LineCount / 2);
        }, () => { });
        yield return new("Second view beside", () => shell.SplitEditorCommand.Execute(SecondView.Beside), () => shell.SplitEditorCommand.Execute(SecondView.Beside));
        yield return new("File changed outside", () => ShowDeletedFileAsync(shell).Forget(_ => { }), () => shell.CloseActiveCommand.Execute(null));
        yield return new("Rename in the code", () =>
        {
            if (Descendants<EditorSurface>(window).FirstOrDefault(editor => editor.IsVisible) is not { } editor) return;
            // The first thing the file declares.
            int at = System.Text.RegularExpressions.Regex.Match(editor.Text, @"(?<=\b(class|record|enum|interface) )\w").Index;
            editor.Renaming.AskAsync(at, ShellViewModel.IdentifierAt(editor.Text, at) ?? "name").Forget(_ => { });
        }, () =>
        {
            foreach (var editor in Descendants<EditorSurface>(window)) editor.Renaming.Cancel();
        });
        foreach (var grouping in ProblemsViewModel.Groupings.Take(2))
        {
            yield return new("Problems " + grouping.Label, () =>
            {
                shell.ShowToolCommand.Execute(Workbenches.Problems);
                foreach (var file in shell.Documents.Select(document => document.State.Path))
                {
                    shell.Diagnostics.Add(new("CS0219", "The variable 'count' is assigned but its value is never used", "Warning", file, 12, 5, 0, 1, ProjectName: "Shop"));
                    shell.Diagnostics.Add(new("CS0103", "The name 'total' does not exist in the current context", "Error", file, 14, 9, 0, 1, ProjectName: "Shop"));
                }
                shell.Problems.Grouping = grouping;
                shell.Problems.Refresh();
            }, () => shell.Problems.Grouping = ProblemsViewModel.Groupings[0]);
        }
        yield return new("API request", () =>
        {
            shell.ShowToolCommand.Execute(Workbenches.ApiClient);
            shell.Features.ApiClient.NewRequestCommand.Execute(null);
        }, () => { });
        foreach (var tab in new[] { "Changes", "History", "Stashes", "Branches", "Compare" }.Index())
        {
            yield return new("Git " + tab.Item, () =>
            {
                shell.ShowToolCommand.Execute(Workbenches.Git);
                shell.Features.Git.SelectedTab = tab.Index;
                shell.Features.Git.IsCommitMenuOpen = tab.Index == 0;
            }, () => shell.Features.Git.IsCommitMenuOpen = false);
        }
        yield return Step("Clone", shell.CloneRepositoryCommand);
        yield return Step("Command palette", shell.CommandPaletteCommand);
        yield return Step("Go to file", shell.QuickOpenCommand);
        yield return Step("Go to symbol", shell.GoToSymbolCommand);
        yield return Step("Recent files", shell.ShowRecentFilesCommand);
        yield return Step("New item", shell.NewWpfItemCommand);
        yield return Step("Paste from history", shell.PasteFromHistoryCommand);
        yield return Step("Structural search", shell.OpenStructuralSearchCommand);
        yield return Step("Service registrations", shell.DiRegistrations.OpenCommand);
        yield return Step("Code metrics", shell.ShowCodeMetricsCommand);
        yield return Step("Unused code", shell.FindUnusedCodeCommand);
        yield return Step("Project dependencies", shell.OpenProjectDependenciesCommand);
        yield return Step("Project properties", shell.OpenProjectPropertiesCommand);
        yield return Step("User secrets", shell.ManageUserSecretsCommand);
        yield return Step("Publish", shell.OpenPublishCommand);
        yield return Step("Regex workbench", shell.OpenRegexWorkbenchCommand);
        yield return Step("Rebase plan", shell.OpenRebasePlanCommand);
        yield return Step("Import SVG", shell.ImportSvgCommand);
        yield return Step("API load run", shell.OpenApiLoadRunCommand);
        yield return Step("Local history", shell.LocalHistoryForWorkspaceCommand);
        yield return Step("Manage layouts", shell.WindowLayouts.ManageCommand);
        yield return Step("Scratchpads", shell.Scratchpad.OpenListCommand);
        yield return Step("Projects to load", shell.ChooseProjectsToLoadCommand);
        yield return Step("Accessibility", shell.Accessibility.RunReportCommand);
    }

    /// <summary>What Escape does in whichever overlay is open.</summary>
    private static void EscapeOverlays(MainWindow window)
    {
        foreach (var overlay in ((Grid)window.FindName("Root")).Children.OfType<FrameworkElement>().Where(child => child.IsVisible && Panel.GetZIndex(child) >= 20).ToArray())
        {
            if (Descendants<FrameworkElement>(overlay).Prepend(overlay).SelectMany(element => element.InputBindings.OfType<KeyBinding>()).FirstOrDefault(binding => binding.Key == Key.Escape) is { } escape)
                escape.Command?.Execute(escape.CommandParameter);
        }
    }

    private static async Task SettleReviewAsync(int milliseconds = 350)
    {
        await Task.Delay(milliseconds);
        await Idle();
    }

    /// <summary>Every text on screen that its place is too small for: trimmed by the text block itself, or cut by something around it.</summary>
    private static IEnumerable<UnfitText> UnfitTexts(FrameworkElement root)
    {
        foreach (var block in Descendants<TextBlock>(root))
        {
            if (!block.IsVisible || block.ActualWidth <= 0 || string.IsNullOrWhiteSpace(block.Text)) continue;
            var needed = NaturalWidth(block);
            var tip = false;
            for (DependencyObject? up = block; up is not null && !tip; up = VisualTreeHelper.GetParent(up)) tip = up is FrameworkElement { ToolTip: not null };
            var shown = VisibleWidth(block, root);
            // Scrolled out of view, or in a tab that is not the front one.
            if (shown <= 0) continue;
            if (block.TextTrimming != TextTrimming.None && block.TextWrapping == TextWrapping.NoWrap && needed > block.ActualWidth + 1)
                yield return new(Short(block.Text), "trimmed", needed - block.ActualWidth, tip, Place(block));
            else if (block.TextWrapping == TextWrapping.NoWrap && needed > shown + 1)
                yield return new(Short(block.Text), "cut", needed - shown, tip, Place(block));
        }
    }

    private static string Short(string text) => text.ReplaceLineEndings(" ") is { Length: > 80 } all ? all[..80] + "…" : text.ReplaceLineEndings(" ");

    private static double NaturalWidth(TextBlock block)
    {
        var text = new FormattedText(block.Text, CultureInfo.CurrentCulture, block.FlowDirection, new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch), block.FontSize, Brushes.Black, null,
            TextOptions.GetTextFormattingMode(block), VisualTreeHelper.GetDpi(block).PixelsPerDip);
        return text.WidthIncludingTrailingWhitespace + block.Padding.Left + block.Padding.Right;
    }

    private static double VisibleWidth(FrameworkElement element, FrameworkElement root)
    {
        var bounds = new Rect(0, 0, Math.Max(element.ActualWidth, 1), Math.Max(element.ActualHeight, 1));
        Visual current = element;
        while (current is not null)
        {
            if (VisualTreeHelper.GetClip(current) is { } clip) bounds.Intersect(clip.Bounds);
            if (bounds.IsEmpty) return 0;
            if (current is UIElement { ClipToBounds: true } clipping) bounds.Intersect(new Rect(clipping.RenderSize));
            if (bounds.IsEmpty) return 0;
            if (ReferenceEquals(current, root) || VisualTreeHelper.GetParent(current) is not Visual parent) break;
            bounds = current.TransformToAncestor(parent).TransformBounds(bounds);
            // A scroll viewer shows more when scrolled; that is not text without room.
            if (current is ScrollContentPresenter) return Math.Min(bounds.Width, element.ActualWidth);
            current = parent;
        }
        return bounds.Width;
    }

    private static string Place(FrameworkElement element)
    {
        var parts = new List<string>();
        for (DependencyObject? up = VisualTreeHelper.GetParent(element); up is not null && parts.Count < 4; up = VisualTreeHelper.GetParent(up))
        {
            if (up is UserControl or ButtonBase or ListBoxItem or TreeViewItem or DataGridCell or ComboBox or TabItem or DataGridColumnHeader or MenuItem) parts.Add(up.GetType().Name);
        }
        return string.Join(" < ", parts);
    }
}
