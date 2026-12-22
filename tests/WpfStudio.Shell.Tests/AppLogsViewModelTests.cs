using System.Globalization;
using System.Windows.Threading;
using WpfStudio.App.Features.AppLogs;
using WpfStudio.Core.AppLogs;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Debug › App logs… over a real log file in a folder of the test's own: finding it from the project, the filters, following the file
/// as it grows, the selected entry with links to source, and the repeated messages. Each test runs on a dispatcher thread, as the view
/// model does in the app, and waits for conditions with a deadline.
/// </summary>
public sealed class AppLogsViewModelTests : IDisposable
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(40);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wpfstudio-applogs-" + Guid.NewGuid().ToString("N"));
    private readonly List<FakeAppLogsHost> _hosts = [];

    private string LogPath => Path.Combine(_root, "Shop", "bin", "Debug", "net10.0", "logs", "shop-20241218.log");

    public AppLogsViewModelTests()
    {
        Write(Path.Combine(_root, "Shop", "Shop.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write(Path.Combine(_root, "Shop", "bin", "Debug", "net10.0", "Shop.dll"), "MZ");
        Write(Path.Combine(_root, "Shop", "Payments.cs"), "class Payments { }\n");
        Write(Path.Combine(_root, "Other", "Payments.cs"), "class Payments { }\n");
        Write(LogPath, string.Concat(
            Line(0, "INF", "Shop.App", "Started"),
            Line(1, "DBG", "Shop.Orders", "Loading order 1"),
            Line(2, "INF", "Shop.Orders", "Order 1 shipped"),
            Line(3, "WRN", "Shop.Orders.Checkout", "Slow checkout for order 2"),
            Line(4, "ERR", "Shop.Payments", "Payment failed for order 3"),
            "System.InvalidOperationException: Card declined\n",
            "   at Shop.Payments.Charge(Order order) in C:\\build\\agent\\src\\Shop\\Payments.cs:line 42\n",
            "   at Shop.Orders.Checkout.Run()\n",
            Line(5, "INF", "Shop.Orders", "Order 4 shipped")));
    }

    public void Dispose()
    {
        // Ends each view model's reading before its files go.
        foreach (var host in _hosts) host.Stop();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>A Serilog text line written <paramref name="minute"/> minutes after 10:00 UTC on 2024-12-18.</summary>
    private static string Line(int minute, string level, string category, string message) =>
        $"{new DateTimeOffset(2024, 12, 18, 10, minute, 0, TimeSpan.Zero).ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture)} [{level}] [{category}] {message}\n";

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private (AppLogsViewModel Model, FakeAppLogsHost Host) Create()
    {
        var host = new FakeAppLogsHost(_root);
        _hosts.Add(host);
        host.Projects.Add(new("Shop", new AppLogProjectInfo(Path.Combine(_root, "Shop", "Shop.csproj"), "Shop", Path.Combine(_root, "Shop", "bin", "Debug", "net10.0"),
            LocalAppData: Path.Combine(_root, "local"), AppData: Path.Combine(_root, "roaming"))));
        host.SolutionFileList.AddRange([Path.Combine(_root, "Other", "Payments.cs"), Path.Combine(_root, "Shop", "Payments.cs")]);
        return (new AppLogsViewModel(host, Poll), host);
    }

    [Fact]
    public Task OpeningFindsTheStartupProjectsLogAndShowsItsEntries() => OnUiThreadAsync(async () =>
    {
        var (model, host) = Create();
        await model.OpenAsync();
        Assert.True(model.IsOpen);
        Assert.Equal([true], host.OpenChanges);
        Assert.Equal("Shop", model.SelectedProject?.Name);
        Assert.Equal("shop-*.log", model.SelectedFile?.Name);
        Assert.Equal("logs folder", model.SelectedFile?.Origin);
        await UntilAsync(() => model.Rows.Count == 6);
        Assert.Equal(LogPath, model.FilePath);
        Assert.Equal("Serilog text", model.FormatText);
        Assert.Equal("6 entries · 1 error · following", model.StatusText);
        Assert.Equal([0, 1, 3, 1, 1, 0], model.Levels.Select(chip => chip.Count));
        Assert.Equal(["", "Shop.Orders", "Shop.App", "Shop.Orders.Checkout", "Shop.Payments"], model.Categories.Select(category => category.Name));
        Assert.Equal("All categories (6)", model.Categories[0].Label);

        // A row shows its entry once its page has been read.
        var error = model.Rows[4];
        await UntilAsync(() => error.IsLoaded);
        Assert.Equal(("ERR", "Shop.Payments", "Payment failed for order 3", true), (error.LevelText, error.Category, error.Message, error.HasException));
        Assert.Equal(new DateTimeOffset(2024, 12, 18, 10, 4, 0, TimeSpan.Zero).ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture), error.Time);
        Assert.Empty(host.Faults);
    });

    [Fact]
    public Task LevelsCategoryTextAndTimeNarrowTheList() => OnUiThreadAsync(async () =>
    {
        var (model, host) = Create();
        await model.OpenAsync();
        await UntilAsync(() => model.Rows.Count == 6);

        model.Levels.Single(chip => chip.Level == AppLogLevel.Information).IsChecked = false;
        await UntilAsync(() => model.Rows.Count == 3);
        // A chip counts what the other filters keep, so hiding a level leaves its count.
        Assert.Equal(3, model.Levels.Single(chip => chip.Level == AppLogLevel.Information).Count);
        Assert.Equal("3 of 6 entries · 1 error · following", model.StatusText);
        model.Levels.Single(chip => chip.Level == AppLogLevel.Information).IsChecked = true;

        // A category keeps those below it.
        model.CategoryFilter = "Shop.Orders";
        await UntilAsync(() => model.Rows.Count == 4);
        model.CategoryFilter = "";

        model.SearchText = "order 1";
        await UntilAsync(() => model.Rows.Count == 2);
        // A pattern that is not valid says why, and searches nothing until it is fixed.
        model.IsRegex = true;
        model.SearchText = "(";
        Assert.NotNull(model.PatternProblem);
        await UntilAsync(() => model.Rows.Count == 6);
        model.SearchText = @"Order \d shipped";
        Assert.Null(model.PatternProblem);
        await UntilAsync(() => model.Rows.Count == 2);
        model.SearchText = "";
        model.IsRegex = false;
        await UntilAsync(() => model.Rows.Count == 6);

        // A custom range in local time: 10:01 to 10:03 UTC, the end minute whole.
        var from = new DateTimeOffset(2024, 12, 18, 10, 1, 0, TimeSpan.Zero).ToLocalTime();
        var to = new DateTimeOffset(2024, 12, 18, 10, 3, 0, TimeSpan.Zero).ToLocalTime();
        model.TimeRange = AppLogTimeRange.Custom;
        Assert.True(model.IsCustomRange);
        Assert.NotEmpty(model.Days);
        (model.FromDay, model.FromHour, model.FromMinute) = (DateOnly.FromDateTime(from.DateTime), from.Hour, from.Minute);
        (model.ToDay, model.ToHour, model.ToMinute) = (DateOnly.FromDateTime(to.DateTime), to.Hour, to.Minute);
        await UntilAsync(() => model.Rows.Count == 3);

        // This run is offered once WpfStudio has started the app, and keeps what was written since.
        Assert.DoesNotContain(model.TimeRanges, choice => choice.Range == AppLogTimeRange.ThisRun);
        host.RunStart = new DateTimeOffset(2024, 12, 18, 10, 4, 0, TimeSpan.Zero);
        model.RunStarted();
        Assert.Contains(model.TimeRanges, choice => choice.Range == AppLogTimeRange.ThisRun);
        model.TimeRange = AppLogTimeRange.ThisRun;
        await UntilAsync(() => model.Rows.Count == 2);
        model.TimeRange = AppLogTimeRange.All;
        await UntilAsync(() => model.Rows.Count == 6);
        Assert.Empty(host.Faults);
    });

    [Fact]
    public Task TheFileIsFollowedAsItGrowsUntilPaused() => OnUiThreadAsync(async () =>
    {
        var (model, host) = Create();
        int ends = 0;
        model.EndRequested += (_, _) => ends++;
        await model.OpenAsync();
        await UntilAsync(() => model.Rows.Count == 6);
        int before = ends;

        File.AppendAllText(LogPath, Line(6, "INF", "Shop.Orders", "Order 5 shipped"));
        await UntilAsync(() => model.Rows.Count == 7);
        Assert.True(ends > before);

        // A line the app has not finished shows at once; when its end and an exception arrive, it is the same entry, counted once.
        File.AppendAllText(LogPath, Line(7, "ERR", "Shop.Payments", "Payment failed for order 6").TrimEnd('\n'));
        await UntilAsync(() => model.Rows.Count == 8);
        model.SelectedRow = model.Rows[7];
        await UntilAsync(() => model.Details is not null);
        File.AppendAllText(LogPath, "\nSystem.TimeoutException: The bank did not answer\n   at Shop.Payments.Charge(Order order) in C:\\build\\agent\\src\\Shop\\Payments.cs:line 57\n");
        await UntilAsync(() => model.Details is { HasException: true });
        Assert.Equal(8, model.Rows.Count);
        Assert.Equal(2, model.Levels.Single(chip => chip.Level == AppLogLevel.Error).Count);
        Assert.Equal("8 entries · 2 errors · following", model.StatusText);

        // Paused, the file is not read; turned back on, what it gained shows.
        model.IsPaused = true;
        Assert.EndsWith("· paused", model.StatusText);
        File.AppendAllText(LogPath, Line(8, "INF", "Shop.Orders", "Order 7 shipped"));
        model.IsPaused = false;
        await UntilAsync(() => model.Rows.Count == 9);

        // Scrolling up turns Follow off; the status says so.
        model.Follow = false;
        Assert.Equal("9 entries · 2 errors", model.StatusText);

        // A rolling logger that starts the file again: read from its start, and said.
        File.WriteAllText(LogPath, Line(9, "INF", "Shop.App", "Started again"));
        await UntilAsync(() => model.Rows.Count == 1);
        Assert.Contains("truncated", model.Notice);
        Assert.Empty(host.Faults);
    });

    [Fact]
    public Task TheSelectedEntryShowsWholeWithLinksToItsSource() => OnUiThreadAsync(async () =>
    {
        var (model, host) = Create();
        await model.OpenAsync();
        await UntilAsync(() => model.Rows.Count == 6);
        model.SelectedRow = model.Rows[4];
        await UntilAsync(() => model.Details is not null);
        var details = model.Details!;
        Assert.Equal(("Payment failed for order 3", "Shop.Payments", false), (details.Message, details.Category, details.IsJson));
        Assert.Equal(3, details.Frames.Count);
        Assert.False(details.Frames[0].IsFrame);
        Assert.Equal(("Payments.cs:42", true), (details.Frames[1].Location, details.Frames[1].HasSource));
        Assert.False(details.Frames[2].HasSource);

        // The build machine's path is not here: the solution's file whose folders match the most of it opens, at the line.
        await model.OpenFrameCommand.ExecuteAsync(details.Frames[1]);
        Assert.Equal([(Path.Combine(_root, "Shop", "Payments.cs"), 42)], host.Shown);

        model.CopyEntryCommand.Execute(null);
        Assert.Contains("Payment failed for order 3", host.Copied.Single());
        Assert.Contains("Card declined", host.Copied.Single());
        Assert.Equal("Copied the entry", host.Statuses[^1]);
        Assert.Empty(host.Faults);
    });

    [Fact]
    public Task TopMessagesGroupRepeatsAndOneFiltersTheEntries() => OnUiThreadAsync(async () =>
    {
        var (model, host) = Create();
        await model.OpenAsync();
        await UntilAsync(() => model.Rows.Count == 6);
        model.SelectedTab = AppLogsViewModel.TopMessagesTab;
        await UntilAsync(() => model.Groups.Count > 0);
        var top = model.Groups[0];
        Assert.Equal(("Order {n} shipped", 2, AppLogLevel.Information), (top.Key, top.Count, top.Level));

        model.ShowGroupCommand.Execute(top);
        Assert.Equal(0, model.SelectedTab);
        Assert.True(model.HasGroupFilter);
        await UntilAsync(() => model.Rows.Count == 2);
        model.ClearGroupFilterCommand.Execute(null);
        await UntilAsync(() => model.Rows.Count == 6);
        Assert.Empty(host.Faults);
    });

    [Fact]
    public Task AFileChosenWithBrowseOpensAndStaysInTheList() => OnUiThreadAsync(async () =>
    {
        var (model, host) = Create();
        string other = Path.Combine(_root, "elsewhere", "service.clef");
        Write(other, "{\"@t\":\"2024-12-18T10:00:00Z\",\"@mt\":\"Hello {Name}\",\"Name\":\"Ada\",\"SourceContext\":\"Service\"}\n");
        host.Browsed = other;
        await model.OpenAsync();
        await model.BrowseCommand.ExecuteAsync(null);
        Assert.Equal(other, model.SelectedFile?.Path);
        Assert.Equal("chosen with Browse…", model.SelectedFile?.Origin);
        await UntilAsync(() => model.Rows.Count == 1 && model.FilePath == other);
        model.SelectedRow = model.Rows[0];
        await UntilAsync(() => model.Details is not null);
        Assert.Equal(("Hello \"Ada\"", true), (model.Details!.Message, model.Details.IsJson));
        Assert.Contains(model.Details.Properties, property => property.Name == "Name");

        // Searching again keeps the chosen file at the top of the list.
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(other, model.Files[0].Path);
        Assert.Equal(other, model.FilePath);
        Assert.Empty(host.Faults);
    });

    [Fact]
    public async Task TheShellCommandWithNothingOpenSaysWhereLogsComeFrom()
    {
        await using var test = new ShellTestContext();
        Assert.Null(test.Shell.AppLogs);
        await test.Shell.OpenAppLogsCommand.ExecuteAsync(null);
        Assert.True(test.Shell.AppLogs!.IsOpen);
        Assert.Empty(test.Shell.AppLogs.Projects);
        Assert.Contains("Browse", test.Shell.AppLogs.FindMessage);
        test.Shell.AppLogs.CloseCommand.Execute(null);
        Assert.False(test.Shell.AppLogs.IsOpen);
    }

    [Theory]
    [InlineData(@"C:\build\agent\src\Shop\Payments.cs", "Shop")]
    [InlineData("/home/runner/work/Other/Payments.cs", "Other")]
    public void AFramesPathIsMatchedToTheSolutionFileWithTheMostFoldersInCommon(string framePath, string folder)
    {
        string[] files = [Path.Combine(_root, "Other", "Payments.cs"), Path.Combine(_root, "Shop", "Payments.cs"), Path.Combine(_root, "Shop", "Orders.cs")];
        Assert.Equal(Path.Combine(_root, folder, "Payments.cs"), AppLogSourceMatch.Find(framePath, files));
        Assert.Null(AppLogSourceMatch.Find(@"C:\src\Missing.cs", files));
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(condition());
    }

    /// <summary>Runs a test on its own dispatcher thread, where the view model's awaits come back as they do on the app's UI thread.</summary>
    private static Task OnUiThreadAsync(Func<Task> test)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await test();
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromMinutes(2));
    }

    private sealed class FakeAppLogsHost(string root) : IAppLogsHost
    {
        private readonly CancellationTokenSource _life = new();
        public List<AppLogProjectChoice> Projects { get; } = [];
        public List<string> SolutionFileList { get; } = [];
        public DateTimeOffset? RunStart { get; set; }
        public string? Browsed { get; set; }
        public List<(string Path, int Line)> Shown { get; } = [];
        public List<string> Copied { get; } = [];
        public List<string> Statuses { get; } = [];
        public List<bool> OpenChanges { get; } = [];
        public List<Exception> Faults { get; } = [];

        public IReadOnlyList<AppLogProjectChoice> AppLogProjects() => Projects;
        public DateTimeOffset? AppRunStarted(string projectPath) => RunStart;
        public string? ActiveLogDocument { get; set; }
        public string? SolutionDirectory => root;
        public IEnumerable<string> SolutionFiles() => SolutionFileList;
        public CancellationToken Lifetime => _life.Token;
        public Task<string?> BrowseAppLogAsync(string? initialDirectory) => Task.FromResult(Browsed);

        public Task ShowAppLogSourceAsync(string path, int line)
        {
            Shown.Add((path, line));
            return Task.CompletedTask;
        }

        public bool CopyAppLogText(string text)
        {
            Copied.Add(text);
            return true;
        }

        public void ShowStatus(string status) => Statuses.Add(status);
        public void AppLogsOpenChanged(bool isOpen) => OpenChanges.Add(isOpen);
        public void ReportFault(Exception fault) => Faults.Add(fault);
        public void Stop() => _life.Cancel();
    }
}
