using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.Benchmarks;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Benchmarks;
using WpfStudio.Workspace;

namespace WpfStudio.App.Tests;

/// <summary>
/// The user guide's benchmark scene; see ShellSmokeTests.GuideScenes.cs for the shared helpers. It writes a small BenchmarkDotNet
/// project into the practice folder, restores it off camera (BenchmarkDotNet comes from nuget.org the first time), and runs its
/// benchmarks for real, twice, with the Medium job: a few minutes each.
/// </summary>
public sealed partial class ShellSmokeTests
{
    private static Dictionary<string, Func<GuideStage, GuideRecorder, Task>> BenchmarkGuideScenes() => new()
    {
        ["benchmarks"] = RecordBenchmarksAsync,
    };

    /// <summary>
    /// The longest one Medium run of the practice benchmarks may take. The scene makes two, about eleven minutes in all, which
    /// is more than the ten minutes the smoke test waits before it calls the shell hung: raise that guard to record this scene.
    /// </summary>
    private const double GuideBenchmarkRunSeconds = 25 * 60;

    /// <summary>BestCustomer as the practice project starts: every order is scanned once for each customer.</summary>
    private const string GuideSlowBestCustomer = """
        _orders.Select(order => order.Customer).Distinct()
                    .Max(customer => _orders.Where(order => order.Customer == customer).Sum(order => order.Total));
        """;

    /// <summary>BestCustomer as the scene types it: the orders are grouped once.</summary>
    private const string GuideFastBestCustomer = "_orders.GroupBy(order => order.Customer).Max(group => group.Sum(order => order.Total));";

    private static async Task RecordBenchmarksAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var shell = stage.Shell;
        var (document, editor) = await GuideBenchProjectAsync(stage);
        using var layout = GuideProfilingLayout(stage);
        await Idle();
        BenchmarksViewModel? model = null;
        try
        {
            recorder.Beat("Compare benchmark runs",
                "Compare benchmark runs. The Benchmarks window runs a project's BenchmarkDotNet benchmarks in Release, keeps each run, and shows which benchmarks got slower or faster since an earlier one.");
            GuideFocus(recorder, 24, XamlLines(stage, editor, 1, GuideLineOf(editor, "public string BuildLines()") - 2));
            await recorder.Hold(2.5);

            recorder.Beat("[Benchmark] methods are measured; the baseline is the one the others are divided by.",
                "Each method marked Benchmark is measured, and the baseline is the one the others are divided by. Params runs every method once for each order count, and Memory diagnoser counts what each call allocates. The project's Main passes its arguments to Benchmark switcher, so the IDE can choose what runs.");
            // A beat starts with the whole window in view, so each one says what to show.
            GuideFocus(recorder, 24, XamlLines(stage, editor, 1, GuideLineOf(editor, "public string BuildLines()") - 2));
            foreach (var (line, weight) in new[] { ("[Benchmark(Baseline = true)]", 1.6), ("[Params(100, 1000)]", 1.4), ("[MemoryDiagnoser]", 1.4) })
            {
                using var mark = XamlLineMark(editor, GuideLineOf(editor, line));
                await recorder.PointAt(mark.Span, weight);
            }

            recorder.Beat("Choose Tools › Benchmarks. The tree lists each class and method, with its parameters.",
                "Choose Tools, then Benchmarks. The tree lists each benchmark project, its classes and its methods, with the parameters beside them. The baseline is in color.");
            await GuideMenuPathAsync(recorder, "_Tools", "Benchmarks\u2026");
            model = shell.Benchmarks ?? throw new InvalidOperationException("The benchmarks window did not open.");
            await GuideWaitAsync(() => !model.IsLoading && model.HasBenchmarks, "the benchmarks to be found", 120);
            var overlay = recorder.Find<BenchmarksOverlay>();
            var tree = recorder.Named<TreeView>("Benchmarks");
            var type = GuideBenchItem(recorder, "ReportBenchmarks");
            var typeNode = (BenchmarkNode)type.DataContext;
            recorder.Focus(GuideBenchLeft(stage, overlay, tree));
            await recorder.Hold(0.8);
            await recorder.Click(Descendants<ToggleButton>(type).First(), () =>
            {
                typeNode.IsExpanded = true;
                GuidePump(400);
            }, 0.8);
            await recorder.PointAt(GuideHeader(type), 1.2);
            await recorder.PointAt(GuideHeader(GuideBenchItem(recorder, "ConcatLines")), 1.2);

            recorder.Beat("Choose the Medium job. Short is quicker, but too rough to tell a change from noise.",
                "Choose a job. Dry only checks that each benchmark runs, and Short gives rough numbers in seconds. To compare runs, choose Medium or Default: their error is small enough to tell a real change from noise.");
            var job = recorder.Named<ComboBox>("Job");
            recorder.Focus(GuideBenchTop(stage, overlay));
            await GuideChooseAsync(recorder, job, "Medium", 1.2);

            recorder.Beat("Keep Measure allocations on. A change counts beyond the threshold and both runs' error.",
                "Keep Measure allocations on, to count the bytes each call allocates. The regression threshold says how far a mean must move to count as slower or faster, and it must also move beyond both runs' error.");
            recorder.Focus(GuideBenchTop(stage, overlay));
            await recorder.PointAt(recorder.Named<CheckBox>("Measure allocations"), 1.4);
            await recorder.PointAt(recorder.Named<ComboBox>("Regression threshold"), 2);

            recorder.Beat("Choose Run beside the class. It builds in Release and measures each benchmark.",
                "Choose Run beside the class. The IDE saves your files, builds the project in Release, and runs each benchmark, with BenchmarkDotNet's output in the Output pane. A Medium run takes a few minutes.");
            await GuideBenchRunAsync(stage, recorder, model, overlay, tree);

            recorder.Beat("The results: each benchmark's mean, error, allocations, and ratio to the baseline.",
                "The results list each benchmark's mean time, its error, what one call allocates, and its ratio to the baseline. This first run has nothing to compare with yet.");
            var grid = recorder.Named<DataGrid>("Results");
            recorder.Focus(GuideBenchResults(stage, overlay, model, grid));
            await recorder.Hold(1);
            await recorder.PointAt(Descendants<DataGridRow>(grid).First(), 1.2);
            await recorder.PointAt(Descendants<DataGridColumnHeader>(grid).First(header => header.Content as string == "Ratio"), 1.4);

            recorder.Beat("Choose Pin as baseline: this run stays the one to beat.",
                "Choose Pin as baseline, so this run stays the one to beat, however many runs come after it. The run list marks it as the baseline.");
            var pin = recorder.Named<Button>("Pin as baseline");
            recorder.Focus(GuideAgentsArea(stage, 16, pin, recorder.Named<ComboBox>("Run")));
            await recorder.Click(pin, () =>
            {
                model.TogglePinCommand.Execute(null);
                GuidePumpUntil(() => model.PinText == "Unpin baseline", 30, () => "the run to be pinned");
                GuidePump(300);
            }, 1.4);
            await recorder.PointAt(recorder.Named<ComboBox>("Run"), 1.2);

            recorder.Beat("Double-click BestCustomer to open it, then make it faster: group the orders once.",
                "Now make a benchmark faster. Double-click Best customer to open it. It scans every order once for each customer. Grouping the orders once gives the same answer in a single pass.");
            await GuideBenchExpandAsync(model);
            recorder.Focus(GuideBenchLeft(stage, overlay, tree));
            var method = GuideBenchItem(recorder, "BestCustomer");
            var methodNode = (BenchmarkNode)method.DataContext;
            await recorder.DoubleClick(GuideHeader(method), () =>
            {
                model.OpenNodeCommand.Execute(methodNode);
                GuidePumpUntil(() => !model.IsOpen && ReferenceEquals(shell.ActiveDocument, document), 20, () => "BestCustomer to open");
                GuidePump(600);
            }, 0.6);
            var first = GuideLineOf(editor, "public decimal BestCustomer()") - 1;
            editor.ScrollToLine(first);
            await Idle();
            GuideFocus(recorder, 24, XamlLines(stage, editor, first, first + 5));
            await recorder.Hold(0.8);
            // From the start of the expression to its end, whatever line ending the editor keeps between its two lines.
            var at = editor.Document.Text.IndexOf("_orders.Select(order => order.Customer)", StringComparison.Ordinal);
            const string end = "Sum(order => order.Total));";
            var after = at < 0 ? -1 : editor.Document.Text.IndexOf(end, at, StringComparison.Ordinal);
            if (after < 0)
            {
                throw new InvalidOperationException("BestCustomer is not as the practice project wrote it.");
            }
            await XamlTypeAsync(recorder, editor, at, after + end.Length - at, GuideFastBestCustomer, perFrame: 3);
            await recorder.Hold(1.2);

            recorder.Beat("Open Benchmarks again and run the class once more.",
                "Open Benchmarks again, and run the class once more with the same job.");
            await GuideMenuPathAsync(recorder, "_Tools", "Benchmarks\u2026");
            await GuideWaitAsync(() => !model.IsLoading && model.HasBenchmarks, "the benchmarks to be found again", 120);
            await GuideBenchExpandAsync(model);
            overlay = recorder.Find<BenchmarksOverlay>();
            tree = recorder.Named<TreeView>("Benchmarks");
            await GuideBenchRunAsync(stage, recorder, model, overlay, tree);

            // What the second run found is said as it is: an unchanged benchmark can move with the computer's load, and then the
            // narration says so rather than calling every other benchmark the same.
            grid = recorder.Named<DataGrid>("Results");
            var lines = model.Results.Where(line => line.Measured).ToArray();
            var best = lines.Where(line => GuideBenchMethod(line) == "BestCustomer").ToArray();
            if (best.Length == 0 || best.Any(line => line.ChangeKind != BenchmarkChangeKind.Faster))
            {
                throw new InvalidOperationException("BestCustomer did not count as faster: " + model.Comparison);
            }
            // The previous run is the pinned one, so what the table shows now is what it shows against the baseline.
            var moved = lines.Where(line => GuideBenchMethod(line) != "BestCustomer" && line.ChangeKind is BenchmarkChangeKind.Slower or BenchmarkChangeKind.Faster).ToArray();
            if (moved.Length == 0)
            {
                recorder.Beat("Set Compare with to Pinned baseline: BestCustomer is faster, and the others stay the same.",
                    "Set Compare with to Pinned baseline, and each benchmark is compared with the run you pinned. Best customer is faster, in green. The others count as the same: none moved beyond both the threshold and its error.");
            }
            else
            {
                var names = moved.Select(GuideBenchMethod).Distinct().ToArray();
                recorder.Beat($"Set Compare with to Pinned baseline: BestCustomer is faster. {GuideBenchList(names)} moved too, with no code change.",
                    $"Set Compare with to Pinned baseline, and each benchmark is compared with the run you pinned. Best customer is faster, in green. {GuideBenchList(names.Select(GuideBenchSpoken).ToArray())} moved too, though {(names.Length == 1 ? "its" : "their")} code did not change: the computer's load moves benchmarks as well, so run again before you trust a change you did not expect.");
            }
            recorder.Focus(GuideBenchTop(stage, overlay));
            await GuideChooseAsync(recorder, recorder.Named<ComboBox>("Compare with"), "Pinned baseline", 0.8);
            grid = recorder.Named<DataGrid>("Results");
            recorder.Focus(GuideBenchResults(stage, overlay, model, grid));
            await recorder.Hold(1);
            foreach (var row in Descendants<DataGridRow>(grid).Where(row => row.Item is BenchmarkResultLine line && GuideBenchMethod(line) == "BestCustomer"))
            {
                await recorder.PointAt(GuideBenchCell(row, "Change"), 1.2);
            }
            foreach (var row in Descendants<DataGridRow>(grid).Where(row => row.Item is BenchmarkResultLine line && moved.Any(other => other.Result.Key == line.Result.Key)))
            {
                await recorder.PointAt(GuideBenchCell(row, "Change"), 1);
            }

            var more = best.Where(line => line.AllocatesMore).ToArray();
            if (more.Length > 0)
            {
                var count = more[0].Parameters.Replace("Orders=", "", StringComparison.Ordinal);
                var sizes = more.Length == best.Length ? "every size" : $"{count} orders";
                var spoken = more.Length == best.Length ? "every order count" : count switch
                {
                    "100" => "a hundred orders",
                    "1000" => "a thousand orders",
                    _ => count + " orders",
                };
                recorder.Beat($"Alloc change: for {sizes}, the faster BestCustomer allocates more.",
                    $"Alloc change shows the other side. For {spoken}, the new Best customer allocates more, because grouping keeps every order in a list. Any increase in allocations is shown, so that you can weigh it against the time saved.");
                recorder.Focus(GuideBenchResults(stage, overlay, model, grid));
                foreach (var row in Descendants<DataGridRow>(grid).Where(row => row.Item is BenchmarkResultLine line && more.Any(other => other.Result.Key == line.Result.Key)))
                {
                    await recorder.PointAt(GuideBenchCell(row, "Alloc change"), 1.6);
                }
                await recorder.Hold(0.8);
            }

            recorder.Beat("Select a result to chart its mean across the runs, with the error shaded.",
                "Select a result to chart its mean across the runs, with the error shaded. A square marks the pinned baseline, and a ring the run shown above.");
            var larger = Descendants<DataGridRow>(grid).First(row => row.Item is BenchmarkResultLine line && GuideBenchMethod(line) == "BestCustomer" && line.Parameters.Contains("1000", StringComparison.Ordinal));
            var chart = recorder.Named<BenchmarkHistoryChart>("Mean across the history");
            recorder.Focus(GuideAgentsArea(stage, 16, larger, chart));
            await recorder.Click(GuideBenchCell(larger, "Method"), () =>
            {
                model.SelectedResult = (BenchmarkResultLine)larger.Item;
                GuidePump(400);
            }, 0.8);
            await recorder.Hold(2.5);

            recorder.Beat("Copy Markdown copies the table for a pull request; Save CSV keeps every number.",
                "Copy Markdown copies the results and their changes as a table for a pull request, and Save CSV writes every number, for a spreadsheet.");
            var copy = recorder.Named<Button>("Copy Markdown");
            var save = recorder.Named<Button>("Save CSV\u2026");
            recorder.Focus(GuideAgentsArea(stage, 24, recorder.Named<Button>(model.PinText), copy, save));
            await recorder.PointAt(copy, 1.6);
            await recorder.PointAt(save, 1.6);
        }
        finally
        {
            // Off camera: the window closed, and the practice file closed without the edit a run did not save.
            if (model is not null)
            {
                model.IsOpen = false;
            }
            await Idle();
            await shell.CloseDocumentAsync(document, discardChanges: true);
            await Idle();
        }
    }

    /// <summary>
    /// Off camera: writes the practice benchmark project into the practice folder, restores it, opens it as the workspace, and opens
    /// ReportBenchmarks.cs at its top.
    /// </summary>
    private static async Task<(EditorViewModel Document, EditorSurface Editor)> GuideBenchProjectAsync(GuideStage stage)
    {
        var shell = stage.Shell;
        var folder = Path.Combine(stage.Practice, "OrderDeskBenchmarks");
        Directory.CreateDirectory(folder);
        foreach (var (name, content) in GuideBenchFiles())
        {
            await File.WriteAllTextAsync(Path.Combine(folder, name), content);
        }
        var project = Path.Combine(folder, "OrderDesk.Benchmarks.csproj");
        if (!string.Equals(shell.Workspace?.Path, project, StringComparison.OrdinalIgnoreCase))
        {
            var restored = await new BuildService().RunAsync(new(project, BuildOperation.Restore));
            if (restored.ExitCode != 0)
            {
                throw new InvalidOperationException("The practice benchmarks did not restore.");
            }
            await LoadSettledWorkspaceAsync(shell, project);
        }
        await shell.OpenDocumentAsync(Path.Combine(folder, "ReportBenchmarks.cs"));
        await Idle();
        var document = shell.ActiveDocument ?? throw new InvalidOperationException("ReportBenchmarks.cs did not open.");
        await document.RefreshAnalysisAsync();
        await Idle();
        var editor = Descendants<EditorSurface>(stage.Window).Single(surface => ReferenceEquals(surface.ViewModel, document));
        editor.ScrollToHome();
        editor.Select(0, 0);
        shell.Status = "Ready";
        await Idle();
        return (document, editor);
    }

    /// <summary>
    /// Presses Run beside the benchmark class, keeps a frame of the run going, and waits off camera for it to end: the video shows
    /// the frame while the narration plays, not the minutes the run takes.
    /// </summary>
    private static async Task GuideBenchRunAsync(GuideStage stage, GuideRecorder recorder, BenchmarksViewModel model, BenchmarksOverlay overlay, TreeView tree)
    {
        var runs = model.Runs.Count;
        var type = GuideBenchItem(recorder, "ReportBenchmarks");
        var node = (BenchmarkNode)type.DataContext;
        var run = Descendants<Button>(GuideHeader(type)).First(button => AutomationProperties.GetName(button) == node.RunToolTip);
        recorder.Focus(GuideBenchLeft(stage, overlay, tree));
        await recorder.Click(run, () =>
        {
            model.RunNodeCommand.Execute(node);
            GuidePumpUntil(() => model.IsRunning, 60, () => "the benchmarks to start");
            GuidePump(400);
        }, 0.8);
        var status = Descendants<TextBlock>(overlay).First(block => block.IsVisible && block.Text == model.Status);
        recorder.Focus(GuideBenchText(stage, 24, status));
        await recorder.Hold(2);
        await GuideWaitAsync(() => !model.IsRunning, "the benchmarks to finish", GuideBenchmarkRunSeconds);
        // Off camera: the run's build changed files under the project, so the shell reloads its project model two seconds later,
        // and the window, taking that for a new solution, reads its benchmarks and history again. The scene goes on once that is over.
        var shell = stage.Shell;
        var clock = Stopwatch.StartNew();
        var quiet = Stopwatch.StartNew();
        while (quiet.Elapsed < TimeSpan.FromSeconds(8))
        {
            if (clock.Elapsed > TimeSpan.FromMinutes(2))
            {
                throw new TimeoutException("Waited two minutes for the benchmarks window to settle after the run.");
            }
            if (shell.IsProjectModelRefreshing || model.IsLoading || !model.HasBenchmarks || model.Results.Count == 0)
            {
                quiet.Restart();
            }
            await Task.Delay(100);
        }
        await GuideBenchExpandAsync(model);
        if (model.Runs.Count == runs || model.SelectedRun?.Run is not { Results.Count: > 0 })
        {
            throw new InvalidOperationException($"The benchmarks measured nothing: {model.Error ?? model.Status}");
        }
        await Idle();
    }

    /// <summary>A result's method without its class: the table shows ReportBenchmarks.BestCustomer.</summary>
    private static string GuideBenchMethod(BenchmarkResultLine line) => line.Method[(line.Method.LastIndexOf('.') + 1)..];

    /// <summary>
    /// Off camera: opens every project and class of the tree. A run's build reloads the workspace, and the tree comes back with its
    /// classes closed.
    /// </summary>
    private static async Task GuideBenchExpandAsync(BenchmarksViewModel model)
    {
        await GuideWaitAsync(() => !model.IsLoading && model.HasBenchmarks, "the benchmarks to be found", 120);
        foreach (var project in model.Projects)
        {
            project.IsExpanded = true;
            foreach (var type in project.Children)
            {
                type.IsExpanded = true;
            }
        }
        await Idle();
    }

    /// <summary>Names as a sentence lists them: A, A and B, or A, B and C.</summary>
    private static string GuideBenchList(IReadOnlyList<string> names) =>
        names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];

    /// <summary>A method's name as the narration says it: ConcatLines as "Concat lines".</summary>
    private static string GuideBenchSpoken(string method) =>
        string.Concat(method.Select((character, index) => index > 0 && char.IsUpper(character) ? " " + char.ToLowerInvariant(character) : character.ToString()));

    private static TreeViewItem GuideBenchItem(GuideRecorder recorder, string name) =>
        recorder.Find<TreeViewItem>(item => item.DataContext is BenchmarkNode node && node.Name == name);

    private static DataGridCell GuideBenchCell(DataGridRow row, string column) =>
        Descendants<DataGridCell>(row).First(cell => cell.Column.Header as string == column);

    /// <summary>The window's heading and choices: the job, allocations, the threshold and what to compare with.</summary>
    /// <summary>The row of choices above the tree, from Job to Compare with. The heading is left out: it stretches across the window.</summary>
    private static Rect GuideBenchTop(GuideStage stage, BenchmarksOverlay overlay) =>
        GuideAgentsArea(stage, 24, GuideBenchNamed<ComboBox>(overlay, "Job"), GuideRecorder.Named<CheckBox>(overlay, "Measure allocations"), GuideBenchNamed<ComboBox>(overlay, "Regression threshold"), GuideBenchNamed<ComboBox>(overlay, "Compare with"));

    /// <summary>A line of text as wide as its words, though the block itself stretches across the window.</summary>
    private static Rect GuideBenchText(GuideStage stage, double margin, TextBlock block)
    {
        var root = (UIElement)stage.Window.Content;
        var area = new Rect(block.TranslatePoint(new Point(0, 0), root), new Size(Math.Min(block.DesiredSize.Width, block.ActualWidth), block.ActualHeight));
        area.Inflate(margin, margin);
        return Rect.Intersect(area, new Rect(0, 0, GuideRecorder.Width, GuideRecorder.Height));
    }

    /// <summary>The choices above the tree and the tree itself, down to its last row.</summary>
    private static Rect GuideBenchLeft(GuideStage stage, BenchmarksOverlay overlay, TreeView tree)
    {
        var rows = Descendants<TreeViewItem>(tree).Where(item => item.IsVisible).ToArray();
        var area = GuideAgentsArea(stage, 16, [GuideBenchNamed<ComboBox>(overlay, "Job"), GuideBenchNamed<ComboBox>(overlay, "Compare with"), .. rows.Select(GuideHeader)]);
        return area;
    }

    /// <summary>The comparison line and the results table, from its headers down to its last row.</summary>
    private static Rect GuideBenchResults(GuideStage stage, BenchmarksOverlay overlay, BenchmarksViewModel model, DataGrid grid)
    {
        var comparison = Descendants<TextBlock>(overlay).First(block => block.IsVisible && block.Text == model.Comparison);
        var rows = Descendants<DataGridRow>(grid).ToArray();
        return GuideAgentsArea(stage, 14, comparison, rows[^1], GuideBenchNamed<ComboBox>(overlay, "Run"));
    }

    private static T GuideBenchNamed<T>(BenchmarksOverlay overlay, string name) where T : FrameworkElement =>
        Descendants<T>(overlay).First(element => element.IsVisible && AutomationProperties.GetName(element) == name);

    /// <summary>The number of the first line of the editor that holds <paramref name="text"/>.</summary>
    private static int GuideLineOf(EditorSurface editor, string text)
    {
        var at = editor.Document.Text.IndexOf(text, StringComparison.Ordinal);
        if (at < 0)
        {
            throw new InvalidOperationException($"The editor has no line with {text}.");
        }
        return editor.Document.GetLineByOffset(at).LineNumber;
    }

    /// <summary>The practice benchmark project: a console app that references BenchmarkDotNet and passes its arguments on.</summary>
    private static IEnumerable<(string Name, string Content)> GuideBenchFiles()
    {
        yield return ("OrderDesk.Benchmarks.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="BenchmarkDotNet" Version="0.15.8" />
              </ItemGroup>
            </Project>

            """);
        yield return ("Program.cs", """
            using BenchmarkDotNet.Running;

            BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);

            """);
        yield return ("ReportBenchmarks.cs", $$"""
            using System.Text;
            using BenchmarkDotNet.Attributes;

            namespace OrderDesk.Benchmarks;

            /// <summary>The daily sales report: a line per order, and the best customer's total.</summary>
            [MemoryDiagnoser]
            public class ReportBenchmarks
            {
                private Order[] _orders = [];

                [Params(100, 1000)]
                public int Orders { get; set; }

                [GlobalSetup]
                public void Setup()
                {
                    _orders = Enumerable.Range(1, Orders).Select(id => new Order(id, $"Customer {id % 40}", id * 1.25m)).ToArray();
                }

                [Benchmark(Baseline = true)]
                public string ConcatLines()
                {
                    var report = "";
                    foreach (var order in _orders)
                    {
                        report += $"{order.Id},{order.Customer},{order.Total}\n";
                    }
                    return report;
                }

                [Benchmark]
                public string BuildLines()
                {
                    var report = new StringBuilder();
                    foreach (var order in _orders)
                    {
                        report.Append(order.Id).Append(',').Append(order.Customer).Append(',').Append(order.Total).Append('\n');
                    }
                    return report.ToString();
                }

                [Benchmark]
                public decimal BestCustomer()
                {
                    return {{GuideSlowBestCustomer}}
                }
            }

            public sealed record Order(int Id, string Customer, decimal Total);

            """);
    }
}
