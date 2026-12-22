using WpfStudio.App.Features.UnusedCode;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;

namespace WpfStudio.Shell.Tests;

/// <summary>Find unused code's overlay against a fake host: the groups, options and filter, the reviewed removal and the ignore list.</summary>
public sealed class UnusedCodeViewModelTests
{
    private const string Folder = @"C:\Shop";
    private const string AppProject = @"C:\Shop\App\App.csproj";
    private const string LibProject = @"C:\Shop\Lib\Lib.csproj";
    private const string Orders = @"C:\Shop\App\Orders.cs";
    private const string Formats = @"C:\Shop\Lib\Formats.cs";

    private static UnusedCodeFinding Finding(string name, string kind = UnusedCodeKinds.Method, string group = UnusedCodeGroups.Unused, string path = Orders,
        string project = AppProject, int start = 10, bool canRemove = true, string? where = null) =>
        new(group, kind, kind == UnusedCodeKinds.Type ? "Class" : null, name, kind == UnusedCodeKinds.Method ? name + "()" : name, kind == UnusedCodeKinds.Type ? "Shop" : "Orders",
            "private", group == UnusedCodeGroups.Probably ? "Its name appears in a string, which reflection or a binding could use" : "Nothing refers to it", where,
            path, 3, 5, start, name.Length, project, Path.GetFileNameWithoutExtension(project), (kind == UnusedCodeKinds.Type ? "T:Shop." : "M:Shop.Orders.") + name, canRemove);

    private sealed class Host : IUnusedCodeHost
    {
        public WorkspaceSnapshot? Workspace { get; set; } = new(Folder + @"\Shop.sln", "10.0",
            [new("1", "App", AppProject, "net10.0", null, true, [new(Orders, "Orders.cs", "Compile")]),
             new("2", "Lib", LibProject, "net10.0", null, false, [new(Formats, "Formats.cs", "Compile")])], []);

        public string? ActivePath { get; set; } = Orders;
        public IReadOnlyList<XamlDocumentOverlay> OpenXamlOverlays() => [];

        public Dictionary<string, UnusedCodeReport> Reports = new(StringComparer.OrdinalIgnoreCase)
        {
            [AppProject] = new(true, [Finding("Spare"), Finding("Total", UnusedCodeKinds.Property, start: 40), Finding("Export", group: UnusedCodeGroups.Probably, start: 80, where: "Orders.cs line 9"),
                Finding("Check", group: UnusedCodeGroups.TestsOnly, start: 120, canRemove: false)], 20, 1, 5, []),
            [LibProject] = new(true, [Finding("Legacy", UnusedCodeKinds.Type, path: Formats, project: LibProject, start: 0)], 8, 1, 5, ["1 XAML file could not be read"]),
        };

        public List<UnusedCodeRequest> Requests = [];

        public Task<UnusedCodeReport> FindUnusedCodeAsync(UnusedCodeRequest request, CancellationToken token)
        {
            lock (Requests) Requests.Add(request);
            return Task.FromResult(Reports[request.ProjectPath!]);
        }

        public UnusedCodeRemovalRequest? Removal;
        public Exception? RemovalFault;
        public WorkspaceEditResult Edits = new([new(Orders, 3, [new TextEdit(10, 30, "")], "HASH")], []);

        public Task<WorkspaceEditResult> RemoveUnusedCodeAsync(UnusedCodeRemovalRequest request, CancellationToken token)
        {
            Removal = request;
            return RemovalFault is { } fault ? Task.FromException<WorkspaceEditResult>(fault) : Task.FromResult(Edits);
        }

        /// <summary>What reached the change review, and whether it was applied: the view model itself never writes.</summary>
        public List<(string Title, WorkspaceEditResult Result)> Reviewed = [];
        public bool Accept;
        public int Applied;

        public Task<bool> ReviewAndApplyAsync(string title, WorkspaceEditResult result)
        {
            Reviewed.Add((title, result));
            if (Accept) Applied++;
            return Task.FromResult(Accept);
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

        public Dictionary<string, List<string>> Ignored = new(StringComparer.OrdinalIgnoreCase);

        public Task<IReadOnlyList<string>> LoadIgnoredAsync(string workspacePath, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<string>>(Ignored.TryGetValue(workspacePath, out var keys) ? [.. keys] : []);

        public Task SaveIgnoredAsync(string workspacePath, IReadOnlyList<string> keys, CancellationToken token)
        {
            Ignored[workspacePath] = [.. keys];
            return Task.CompletedTask;
        }

        public string Status = "";
        public void ShowStatus(string status) => Status = status;
        public int OverlayChanges;
        public void UnusedCodeOverlayChanged() => OverlayChanges++;
    }

    private static async Task<(UnusedCodeViewModel Unused, Host Host)> FoundAsync(Host? host = null)
    {
        host ??= new Host();
        var unused = new UnusedCodeViewModel(host);
        unused.Open();
        await unused.FindCommand.ExecuteAsync(null);
        return (unused, host);
    }

    private static UnusedCodeRow Row(UnusedCodeViewModel unused, string name) => unused.Listed.Single(row => row.Finding.Name == name);
    private static string[] Titles(UnusedCodeViewModel unused) => [.. unused.Rows.Select(row => row is UnusedCodeHeaderRow header ? $"{header.Level}:{header.Title} ({header.Count})" : "3:" + ((UnusedCodeRow)row).Finding.Name)];

    [Fact]
    public async Task FindAsksProjectByProjectInOneRunAndFillsTheGroups()
    {
        var (unused, host) = await FoundAsync();

        Assert.Equal(2, host.Requests.Count);
        Assert.Single(host.Requests.Select(request => request.RunId).Distinct());
        Assert.All(host.Requests, request => Assert.Equal(2, request.RunSize));
        Assert.Equal([AppProject, LibProject], host.Requests.Select(request => request.ProjectPath).Order());
        // Unused first, by project and file; the probable group starts folded.
        Assert.Equal(["0:Unused (3)", "1:App (2)", "2:Orders.cs (2)", "3:Spare", "3:Total", "1:Lib (1)", "2:Formats.cs (1)", "3:Legacy",
            "0:Only tests use (1)", "1:App (1)", "2:Orders.cs (1)", "3:Check", "0:Probably unused (1)"], Titles(unused));
        Assert.Contains("3 unused, 1 used only by tests, 1 probably unused in 2 projects", unused.Summary, StringComparison.Ordinal);
        Assert.Equal("1 XAML file could not be read", unused.Limits);
        Assert.True(unused.HasResults);

        await unused.ActivateCommand.ExecuteAsync(unused.Rows.OfType<UnusedCodeHeaderRow>().Single(header => header.Title == "Probably unused"));
        var export = Assert.IsType<UnusedCodeRow>(unused.Rows[^1]);
        Assert.Equal("Its name appears in a string, which reflection or a binding could use (Orders.cs line 9)", export.Reason);
        Assert.True(export.IsProbable);
    }

    [Fact]
    public async Task CurrentFileAsksOnlyItsProject()
    {
        var host = new Host();
        var unused = new UnusedCodeViewModel(host);
        unused.Scope = unused.Scopes.Single(scope => scope.Scope == UnusedCodeScope.File);
        await unused.FindCommand.ExecuteAsync(null);
        var request = Assert.Single(host.Requests);
        Assert.Equal((AppProject, Orders, 1), (request.ProjectPath, request.FilePath, request.RunSize));

        host.ActivePath = null;
        await unused.FindCommand.ExecuteAsync(null);
        Assert.Single(host.Requests);
        Assert.Equal("Open a C# file of the loaded solution to check it.", unused.Error);
    }

    [Fact]
    public async Task OptionsAndFilterChangeWhatIsListed()
    {
        var host = new Host();
        var unused = new UnusedCodeViewModel(host) { LibraryPublicMembers = true, EnumMembers = true, TestOnly = false, ApplicationPublicMembers = false };
        await unused.FindCommand.ExecuteAsync(null);
        Assert.All(host.Requests, request => Assert.Equal(new UnusedCodeSettings(false, true, true, false), request.Settings));
        Assert.Null(unused.OptionsNote);
        unused.EnumMembers = false;
        Assert.NotNull(unused.OptionsNote);
        unused.EnumMembers = true;
        Assert.Null(unused.OptionsNote);

        unused.Filter = "tot";
        Assert.Equal(["Total"], unused.Listed.Select(row => row.Finding.Name));
        unused.Filter = "formats";
        Assert.Equal(["Legacy"], unused.Listed.Select(row => row.Finding.Name));
        unused.Filter = "";
        unused.ShowMethods = false;
        Assert.Equal(["Legacy", "Total"], unused.Listed.Select(row => row.Finding.Name).Order());
        unused.ShowTypes = false;
        unused.ShowProperties = false;
        Assert.Empty(unused.Listed);
        Assert.Empty(unused.Rows);
        Assert.False(unused.CopyListCommand.CanExecute(null));
    }

    [Fact]
    public async Task RemoveGoesToTheChangeReviewAndWritesNothingBeforeItIsApplied()
    {
        var (unused, host) = await FoundAsync();
        Row(unused, "Spare").IsChecked = true;
        Row(unused, "Check").IsChecked = true;
        unused.CheckChangedCommand.Execute(null);

        await unused.RemoveCommand.ExecuteAsync(null);
        // Check is only used by tests, so it cannot be removed here; Spare goes to the review as the worker computed it.
        var target = Assert.Single(host.Removal!.Targets);
        Assert.Equal((Orders, 10, "Spare", UnusedCodeKinds.Method), (target.Path, target.Start, target.Name, target.Kind));
        var (title, result) = Assert.Single(host.Reviewed);
        Assert.Equal("Remove unused method Spare", title);
        Assert.Same(host.Edits, result);
        Assert.Equal(0, host.Applied);
        Assert.Contains(unused.Listed, row => row.Finding.Name == "Spare");
        Assert.Equal("Nothing was removed.", host.Status);

        host.Accept = true;
        await unused.RemoveCommand.ExecuteAsync(null);
        Assert.Equal(1, host.Applied);
        Assert.DoesNotContain(unused.Listed, row => row.Finding.Name == "Spare");
        Assert.Contains("Removed 1 declaration; 1 could not be removed here", unused.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARemovalTheWorkerRefusesIsShownAndNothingIsReviewed()
    {
        var (unused, host) = await FoundAsync();
        unused.SelectedRow = Row(unused, "Spare");
        host.RemovalFault = new InvalidOperationException("Spare is no longer where it was found in Orders.cs. Find unused code again.");
        await unused.RemoveCommand.ExecuteAsync(null);
        Assert.Equal("Spare is no longer where it was found in Orders.cs. Find unused code again.", unused.Error);
        Assert.Empty(host.Reviewed);

        host.RemovalFault = null;
        host.Edits = new([], ["Orders.cs now declares no types."]);
        await unused.RemoveCommand.ExecuteAsync(null);
        Assert.Equal("Orders.cs now declares no types.", unused.Error);
        Assert.Empty(host.Reviewed);
    }

    [Fact]
    public async Task IgnoreSurvivesReopeningAndShowIgnoredBringsItBack()
    {
        var (unused, host) = await FoundAsync();
        unused.SelectedRow = Row(unused, "Total");
        await unused.IgnoreCommand.ExecuteAsync(null);
        Assert.DoesNotContain(unused.Listed, row => row.Finding.Name == "Total");
        Assert.Equal(1, unused.IgnoredCount);
        Assert.Equal(["M:Shop.Orders.Total"], host.Ignored[Folder + @"\Shop.sln"]);

        var (reopened, _) = await FoundAsync(host);
        Assert.DoesNotContain(reopened.Listed, row => row.Finding.Name == "Total");
        Assert.Equal(1, reopened.IgnoredCount);
        reopened.ShowIgnored = true;
        var total = Row(reopened, "Total");
        Assert.True(total.IsIgnored);

        // Ignore on rows that are all ignored stops ignoring them.
        reopened.SelectedRow = total;
        await reopened.IgnoreCommand.ExecuteAsync(null);
        Assert.False(total.IsIgnored);
        Assert.Empty(host.Ignored[Folder + @"\Shop.sln"]);
    }

    [Fact]
    public async Task OpenGoesToTheDeclarationAndKeepsTheResults()
    {
        var (unused, host) = await FoundAsync();
        var rows = unused.Rows.Count;
        await unused.ActivateCommand.ExecuteAsync(Row(unused, "Spare"));
        Assert.Equal((Orders, 3, 5), host.Navigated);
        Assert.False(unused.IsOpen);
        Assert.Equal(rows, unused.Rows.Count);
        unused.Open();
        Assert.True(unused.IsOpen);
        Assert.Equal(rows, unused.Rows.Count);
        Assert.Equal(2, host.Requests.Count);
    }

    [Fact]
    public async Task CopyListCopiesTheListedRowsAsTabSeparatedText()
    {
        var (unused, host) = await FoundAsync();
        unused.Filter = "Spare";
        unused.CopyListCommand.Execute(null);
        var lines = host.Copied!.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Group\tProject\tFile\tLine\tKind\tName\tContainer\tAccessibility\tReason", lines[0]);
        Assert.Equal($"Unused\tApp\t{Orders}\t3\tMethod\tSpare()\tOrders\tprivate\tNothing refers to it", lines[1]);
        Assert.Equal(2, lines.Length);
    }
}

/// <summary>Find unused code inside the real shell: the designer's native preview stays hidden while the overlay is open.</summary>
public sealed class UnusedCodeShellTests
{
    [Fact]
    public async Task TheNativePreviewStaysHiddenWhenAChangeReviewOverTheOverlayCloses()
    {
        await using var context = new ShellTestContext();
        var shell = context.Shell;
        shell.Workspace = new(Path.Combine(context.Root, "Shop.sln"), "10.0", [], []);
        shell.FindUnusedCodeCommand.Execute(null);
        Assert.True(shell.UnusedCode!.IsOpen);
        Assert.True(shell.Designer.IsOverlayOpen);

        // Remove… opens the change review over the overlay; closing it leaves the overlay open.
        var path = await context.CreateFileAsync("Orders.cs", "class Orders { void Spare() {} }");
        var review = shell.ChangeReview.ShowAsync("Remove unused method Spare", [new FileChange(path, "class Orders { void Spare() {} }", "class Orders { }", "Spare")], "");
        Assert.True(shell.Designer.IsOverlayOpen);
        shell.ChangeReview.CancelCommand.Execute(null);
        await review;
        Assert.True(shell.UnusedCode.IsOpen);
        Assert.True(shell.Designer.IsOverlayOpen);

        shell.UnusedCode.CloseCommand.Execute(null);
        Assert.False(shell.Designer.IsOverlayOpen);
    }
}
