using WpfStudio.App.Features.CodeMetrics;
using WpfStudio.App.Features.Git;
using WpfStudio.Contracts;
using WpfStudio.Core.CodeMetrics;

namespace WpfStudio.Shell.Tests;

/// <summary>Code > Code metrics… against a fake language worker and Git: the tree, sorting, the attention filter, opening a row and the Hotspots tab.</summary>
public sealed class CodeMetricsViewModelTests
{
    private const string Folder = @"C:\Shop";
    private const string ShopProject = @"C:\Shop\Shop\Shop.csproj";
    private const string TestsProject = @"C:\Shop\Shop.Tests\Shop.Tests.csproj";
    private const string OrderFile = @"C:\Shop\Shop\Order.cs";
    private const string CartFile = @"C:\Shop\Shop\Cart.cs";
    private const string ImportFile = @"C:\Shop\Shop\Import\Importer.cs";

    private static CodeMetricsResult ShopResult(long generation) => new(generation, true, ShopProject, "Shop",
    [
        new("Shop", "Order", "Class", OrderFile, 3, 14, 1, 0, 80, 0, [0],
        [
            new("Save()", "Method", OrderFile, 10, 17, 20, 40, 30, 1500, [0, 1]),
            new("Total", "Property", OrderFile, 60, 16, 1, 1, 1, 5, []),
        ]),
        new("Shop", "Cart", "Class", CartFile, 2, 14, 1, 0, 20, 0, [],
        [
            new("Add(Order)", "Method", CartFile, 5, 17, 3, 6, 4, 60, [2]),
        ]),
        new("Shop.Import", "Importer", "Class", ImportFile, 4, 14, 2, 0, 420, 0, [],
        [
            // A long method: maintainability 10, below the default threshold of 20.
            new("Run()", "Method", ImportFile, 8, 17, 5, 410, 400, 50000, [1]),
        ]),
    ], ["System.Collections.Generic.List<T>", "Shop.Customer", "Shop.Order"], 3, 1);

    private static CodeMetricsResult TestsResult(long generation) => new(generation, true, TestsProject, "Shop.Tests",
        [new("Shop.Tests", "OrderTests", "Class", @"C:\Shop\Shop.Tests\OrderTests.cs", 3, 14, 1, 0, 12, 0, [], [new("Saves()", "Method", @"C:\Shop\Shop.Tests\OrderTests.cs", 6, 17, 1, 4, 2, 30, [0])])],
        ["Shop.Order"], 1, 0);

    private sealed class Host : ICodeMetricHost
    {
        public WorkspaceSnapshot? Workspace { get; set; } = new(Folder + @"\Shop.sln", "10.0",
        [
            new("1", "Shop", ShopProject, "net10.0", null, true, [new(OrderFile, "Order.cs", "Compile"), new(CartFile, "Cart.cs", "Compile"), new(ImportFile, "Importer.cs", "Compile")]),
            new("2", "Shop.Tests", TestsProject, "net10.0", null, false, [new(@"C:\Shop\Shop.Tests\OrderTests.cs", "OrderTests.cs", "Compile")]),
            new("3", "Legacy", @"C:\Shop\Legacy\Legacy.vbproj", "net48", null, false, []),
        ], []);

        public string? ActiveCSharpFile { get; set; }
        public CancellationToken Lifetime => CancellationToken.None;
        public int Syncs;

        public Task SyncEditorsAsync(CancellationToken token)
        {
            Syncs++;
            return Task.CompletedTask;
        }

        public List<CodeMetricsRequest> Requests = [];
        /// <summary>When set, the second project waits for it, as a slow worker would.</summary>
        public TaskCompletionSource<CodeMetricsResult>? Pending;

        public Task<CodeMetricsResult> GetCodeMetricsAsync(CodeMetricsRequest request, CancellationToken token)
        {
            Requests.Add(request);
            if (request.ProjectPath == TestsProject && Pending is { } pending) return pending.Task.WaitAsync(token);
            return Task.FromResult(request.ProjectPath == ShopProject ? ShopResult(request.Generation) : TestsResult(request.Generation));
        }

        public CodeMetricHistoryRead History = new(null, null, "This folder is not in a Git repository, so there is no change history to rank by.");
        public List<DateTimeOffset?> HistoryReads = [];
        /// <summary>When set, the next history read waits for it and, as a slow Git might, ignores being cancelled.</summary>
        public TaskCompletionSource<CodeMetricHistoryRead>? HeldHistory;

        public Task<CodeMetricHistoryRead> ReadChangeHistoryAsync(string workspacePath, DateTimeOffset? since, CancellationToken token)
        {
            HistoryReads.Add(since);
            if (HeldHistory is { } held)
            {
                HeldHistory = null;
                return held.Task;
            }
            return Task.FromResult(History);
        }

        public (string Path, int Line, int Column)? Navigated;

        public Task NavigateAsync(string path, int line, int column)
        {
            Navigated = (path, line, column);
            return Task.CompletedTask;
        }

        public string? Copied;

        public bool CopyText(string text)
        {
            Copied = text;
            return true;
        }

        public Task<string?> PickCsvPathAsync(string suggestedFileName) => Task.FromResult<string?>(null);
        public CodeMetricThresholds? Saved;
        public int Saves;
        public Task<CodeMetricThresholds?> LoadThresholdsAsync(string workspacePath, CancellationToken token) => Task.FromResult(Saved);

        public void SaveThresholds(string workspacePath, CodeMetricThresholds thresholds)
        {
            Saved = thresholds;
            Saves++;
        }

        public string Status = "";
        public void ReportStatus(string status) => Status = status;
        public List<bool> Overlay = [];
        public void OverlayChanged(bool open) => Overlay.Add(open);
        public DateTimeOffset Now => new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;
    }

    private static async Task<(CodeMetricsViewModel Metrics, Host Host)> CalculatedAsync(Host? host = null)
    {
        host ??= new Host();
        var metrics = new CodeMetricsViewModel(host);
        await metrics.OpenCommand.ExecuteAsync(null);
        await metrics.CalculateCommand.ExecuteAsync(null);
        return (metrics, host);
    }

    private static string[] Names(CodeMetricsViewModel metrics) => [.. metrics.Rows.Select(row => row.Name)];

    [Fact]
    public async Task ThePaletteOffersCodeMetricsAndWithoutASolutionItSaysWhatToOpen()
    {
        await using var test = new ShellTestContext();
        var shell = test.Shell;
        shell.Palette.OpenCommands("> Code metrics");
        var entry = Assert.Single(shell.Palette.Results, entry => entry.Label == "Code metrics…");
        Assert.Equal("Code", entry.Category);
        shell.Palette.CloseCommand.Execute(null);

        await shell.ShowCodeMetricsCommand.ExecuteAsync(null);
        Assert.False(shell.CodeMetrics.IsOpen);
        Assert.False(shell.Designer.IsOverlayOpen);
        Assert.Equal("Open a solution or project to calculate its code metrics.", shell.Status);
    }

    [Fact]
    public async Task NothingIsMeasuredUntilCalculateAndThenTheTreeAddsUp()
    {
        var host = new Host();
        var metrics = new CodeMetricsViewModel(host);
        await metrics.OpenCommand.ExecuteAsync(null);
        Assert.True(metrics.IsOpen);
        Assert.Equal([true], host.Overlay);
        Assert.Empty(host.Requests);
        // C# projects only, by name, after the whole solution.
        Assert.Equal(["Whole solution", "Shop", "Shop.Tests"], metrics.Scopes.Select(scope => scope.Title));

        await metrics.CalculateCommand.ExecuteAsync(null);
        Assert.Equal(1, host.Syncs);
        Assert.Equal([ShopProject, TestsProject], host.Requests.Select(request => request.ProjectPath));
        Assert.All(host.Requests, request => Assert.Null(request.FilePath));
        Assert.True(metrics.HasResults);
        Assert.False(metrics.IsCalculating);
        Assert.Equal(1, metrics.Progress);
        Assert.Contains("4 types in 4 files; 1 generated file left out.", metrics.Status, StringComparison.Ordinal);

        // Projects and namespaces open, types closed.
        Assert.Equal(["Shop", "Shop", "Cart", "Order", "Shop.Import", "Importer", "Shop.Tests", "Shop.Tests", "OrderTests"], Names(metrics));
        var shop = metrics.Rows[0];
        Assert.Equal(CodeMetricLevel.Project, shop.Node.Level);
        Assert.Equal(20 + 1 + 3 + 5, shop.CyclomaticComplexity);
        Assert.Equal(80 + 20 + 420, shop.SourceLines);
        Assert.Equal(3, shop.ClassCoupling);
        Assert.Equal("2", shop.DepthOfInheritance);
        var order = metrics.Rows.Single(row => row.Name == "Order");
        Assert.Equal(CodeMetricMath.RoundedAverage([CodeMetricMath.MaintainabilityIndex(1500, 20, 30), CodeMetricMath.MaintainabilityIndex(5, 1, 1)]), order.MaintainabilityIndex);
        Assert.Equal(new System.Windows.Thickness(32, 0, 0, 0), order.Indent);

        order.ShowsChildren = true;
        Assert.Equal(["Shop", "Shop", "Cart", "Order", "Save()", "Total", "Shop.Import", "Importer", "Shop.Tests", "Shop.Tests", "OrderTests"], Names(metrics));
        order.ShowsChildren = false;
        Assert.DoesNotContain("Save()", Names(metrics));
    }

    [Fact]
    public async Task HeadersSortEachLevelAndTheAttentionFilterKeepsWhatIsAboveTheMarkedRows()
    {
        var (metrics, host) = await CalculatedAsync();
        metrics.SortCommand.Execute(CodeMetricColumn.Complexity);
        Assert.True(metrics.SortDescending);
        // Projects by complexity (29, then 1), then the namespaces and types inside each, largest first.
        Assert.Equal(["Shop", "Shop", "Order", "Cart", "Shop.Import", "Importer", "Shop.Tests", "Shop.Tests", "OrderTests"], Names(metrics));
        metrics.SortCommand.Execute(CodeMetricColumn.Complexity);
        Assert.False(metrics.SortDescending);
        Assert.Equal(["Shop.Tests", "Shop.Tests", "OrderTests", "Shop", "Shop.Import", "Importer", "Shop", "Cart", "Order"], Names(metrics));

        // Save has complexity 20 (15 or more); Run and its type Importer have maintainability 10 (below 20).
        Assert.Equal(3, metrics.AttentionCount);
        metrics.AttentionOnly = true;
        Assert.Equal(["Shop", "Shop.Import", "Importer", "Run()", "Shop", "Order", "Save()"], Names(metrics));
        Assert.True(metrics.Rows.Single(row => row.Name == "Order").IsOpenedByFilter);
        Assert.Equal("Complexity 20 is 15 or more", metrics.Rows.Single(row => row.Name == "Save()").AttentionReason);

        // A threshold changed in the overlay marks again at once and is remembered for the workspace.
        metrics.ComplexityThreshold = 25;
        Assert.Equal(new CodeMetricThresholds(25, 20), host.Saved);
        Assert.Equal(["Shop", "Shop.Import", "Importer", "Run()"], Names(metrics));
        metrics.AttentionOnly = false;

        metrics.Search = "cart";
        Assert.Equal(["Shop", "Shop", "Cart", "Add(Order)"], Names(metrics));
        metrics.Search = "zzz";
        Assert.True(metrics.NothingMatches);
    }

    [Fact]
    public async Task ThresholdsAreReadForTheWorkspaceWhenTheOverlayOpens()
    {
        var host = new Host { Saved = new(3, 50) };
        var metrics = new CodeMetricsViewModel(host);
        await metrics.OpenCommand.ExecuteAsync(null);
        Assert.Equal((3, 50), (metrics.ComplexityThreshold, metrics.MaintainabilityThreshold));
        // Reading them is not a change to save.
        Assert.Equal(0, host.Saves);
    }

    [Fact]
    public async Task OpeningARowAsksTheShellForItsDeclaration()
    {
        var (metrics, host) = await CalculatedAsync();
        var order = metrics.Rows.Single(row => row.Name == "Order");
        order.ShowsChildren = true;
        var save = metrics.Rows.Single(row => row.Name == "Save()");
        await metrics.OpenRowCommand.ExecuteAsync(save);
        Assert.Equal((OrderFile, 10, 17), host.Navigated);
        Assert.False(metrics.IsOpen);

        // A namespace has no declaration: Enter opens or closes it instead.
        host.Navigated = null;
        var import = metrics.Rows.Single(row => row.Name == "Shop.Import");
        await metrics.OpenRowCommand.ExecuteAsync(import);
        Assert.Null(host.Navigated);
        Assert.DoesNotContain("Importer", Names(metrics));
    }

    [Fact]
    public async Task TheFileInTheEditorIsAScopeOfItsOwn()
    {
        var host = new Host { ActiveCSharpFile = CartFile };
        var metrics = new CodeMetricsViewModel(host);
        await metrics.OpenCommand.ExecuteAsync(null);
        Assert.Equal("This file: Cart.cs", metrics.Scopes[^1].Title);
        metrics.Scope = metrics.Scopes[^1];
        await metrics.CalculateCommand.ExecuteAsync(null);
        var request = Assert.Single(host.Requests);
        Assert.Equal((ShopProject, CartFile), (request.ProjectPath, request.FilePath));
    }

    [Fact]
    public async Task CancelKeepsWhatWasMeasured()
    {
        var host = new Host { Pending = new() };
        var metrics = new CodeMetricsViewModel(host);
        await metrics.OpenCommand.ExecuteAsync(null);
        var running = metrics.CalculateCommand.ExecuteAsync(null);
        Assert.True(metrics.IsCalculating);
        metrics.CalculateCancelCommand.Execute(null);
        await running;
        Assert.False(metrics.IsCalculating);
        Assert.Equal("Shop", Assert.Single(metrics.Rows, row => row.Node.Level == CodeMetricLevel.Project).Name);
        Assert.Contains("Stopped after 1 of 2 projects.", metrics.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAGitRepositoryTheHotspotsTabSaysSo()
    {
        var host = new Host();
        var metrics = new CodeMetricsViewModel(host);
        await metrics.OpenCommand.ExecuteAsync(null);
        metrics.IsHotspotsTab = true;
        // Before Calculate there is nothing to rank, and Git is not asked.
        Assert.Contains("Calculate the code metrics first", metrics.HotspotsMessage, StringComparison.Ordinal);
        Assert.Empty(host.HistoryReads);

        await metrics.CalculateCommand.ExecuteAsync(null);
        Assert.Equal("This folder is not in a Git repository, so there is no change history to rank by.", metrics.HotspotsMessage);
        Assert.Empty(metrics.Hotspots);
        Assert.Equal([host.Now.AddMonths(-12)], host.HistoryReads);
    }

    [Fact]
    public async Task HotspotsRankComplexityTimesChangesAndOpenTheirDeclaration()
    {
        var history = CodeMetricGitLog.Parse("\u001ea\u001f1765000000\0\nShop/Order.cs\0Shop/Cart.cs\0\u001eb\u001f1765100000\0\nShop/Order.cs\0");
        var host = new Host { History = new(Folder, history) };
        var (metrics, _) = await CalculatedAsync(host);
        metrics.IsHotspotsTab = true;
        Assert.Null(metrics.HotspotsMessage);
        Assert.Equal([("Order.Save()", 40L), ("Cart.Add(Order)", 3L), ("Order.Total", 2L)], metrics.Hotspots.Select(row => (row.Name, row.Score)));
        Assert.Equal("2025-12-07", metrics.Hotspots[0].LastChanged);

        metrics.RankTypes = true;
        Assert.Equal([("Shop.Order", 42L), ("Shop.Cart", 3L)], metrics.Hotspots.Select(row => (row.Name, row.Score)));
        // The same period is not read again for another ranking; another period is.
        Assert.Single(host.HistoryReads);
        metrics.Period = metrics.Periods.Single(period => period.Period == CodeMetricPeriod.AllTime);
        Assert.Equal([host.Now.AddMonths(-12), null], host.HistoryReads);

        metrics.CopyAsTextCommand.Execute(null);
        Assert.StartsWith("Name\tKind\tComplexity\tChanges\tLast changed\tScore", host.Copied, StringComparison.Ordinal);
        await metrics.OpenRowCommand.ExecuteAsync(metrics.Hotspots[0]);
        Assert.Equal((OrderFile, 3, 14), host.Navigated);
    }

    [Fact]
    public async Task GoingBackToAPeriodWhileAnotherIsStillReadShowsThatPeriodsRanking()
    {
        var twelveMonths = CodeMetricGitLog.Parse("\u001ea\u001f1765000000\0\nShop/Order.cs\0Shop/Cart.cs\0\u001eb\u001f1765100000\0\nShop/Order.cs\0");
        var allTime = CodeMetricGitLog.Parse("\u001ec\u001f1600000000\0\nShop/Cart.cs\0\u001ed\u001f1600100000\0\nShop/Cart.cs\0\u001ee\u001f1600200000\0\nShop/Cart.cs\0");
        var host = new Host { History = new(Folder, twelveMonths) };
        var (metrics, _) = await CalculatedAsync(host);
        var a = metrics.Period;
        metrics.IsHotspotsTab = true;
        (string, long)[] rankingOfA = [("Order.Save()", 40L), ("Cart.Add(Order)", 3L), ("Order.Total", 2L)];
        Assert.Equal(rankingOfA, metrics.Hotspots.Select(row => (row.Name, row.Score)));

        // B's read is held, A is chosen again before it answers, and then B's answer arrives.
        var held = host.HeldHistory = new TaskCompletionSource<CodeMetricHistoryRead>();
        metrics.Period = metrics.Periods.Single(period => period.Period == CodeMetricPeriod.AllTime);
        Assert.Empty(metrics.Hotspots);
        Assert.True(metrics.IsReadingHistory);
        metrics.Period = a;
        Assert.Equal(rankingOfA, metrics.Hotspots.Select(row => (row.Name, row.Score)));
        Assert.False(metrics.IsReadingHistory);
        held.SetResult(new(Folder, allTime));
        await Task.Yield();

        Assert.Same(a, metrics.Period);
        Assert.Equal(rankingOfA, metrics.Hotspots.Select(row => (row.Name, row.Score)));
        Assert.Null(metrics.HotspotsMessage);
        Assert.False(metrics.IsReadingHistory);
        // A's read was kept, so only B was read again.
        Assert.Equal([host.Now.AddMonths(-12), null], host.HistoryReads);
        // Choosing B once more reads it afresh and shows its own ranking.
        host.History = new(Folder, allTime);
        metrics.Period = metrics.Periods.Single(period => period.Period == CodeMetricPeriod.AllTime);
        Assert.Equal([("Cart.Add(Order)", 9L)], metrics.Hotspots.Select(row => (row.Name, row.Score)));
    }

    [Fact]
    public async Task CopyAsTextTakesTheRowsTheFiltersShowIncludingClosedOnes()
    {
        var (metrics, host) = await CalculatedAsync();
        metrics.Search = "Order";
        metrics.CopyAsTextCommand.Execute(null);
        var lines = host.Copied!.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        // Add(Order) matches too, so Cart is listed above it.
        Assert.Equal(["Shop", "  Shop", "    Cart", "      Add(Order)", "    Order", "      Save()", "      Total", "Shop.Tests", "  Shop.Tests", "    OrderTests", "      Saves()"],
            lines.Skip(1).Select(line => line.Split('\t')[0]));
        Assert.Equal("Code metrics copied as text", host.Status);
    }

    [Fact]
    public async Task AnotherWorkspaceDropsTheResults()
    {
        var (metrics, host) = await CalculatedAsync();
        metrics.WorkspaceChanged(host.Workspace);
        Assert.True(metrics.HasResults);
        metrics.WorkspaceChanged(null);
        Assert.False(metrics.HasResults);
        Assert.Empty(metrics.Rows);
        Assert.False(metrics.IsOpen);
    }
}
