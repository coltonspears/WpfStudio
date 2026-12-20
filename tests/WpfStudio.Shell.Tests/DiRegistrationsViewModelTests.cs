using WpfStudio.App.Features.DiRegistrations;
using WpfStudio.Contracts;

namespace WpfStudio.Shell.Tests;

/// <summary>The service registrations overlay against a fake host: the list, its filter and dropdowns, the details tree, going there and the problems.</summary>
public sealed class DiRegistrationsViewModelTests
{
    private const string App = @"C:\Shop\App\App.csproj", Core = @"C:\Shop\Core\Core.csproj";
    private const string Startup = @"C:\Shop\App\Startup.cs", Services = @"C:\Shop\Core\CoreServices.cs";

    private static SourceLocation At(string path, int line, string? display = null) => new(path, line * 10, 5, line, 9, display, LineText: "line " + line);

    private static DiRegistrationEntry Entry(int id, string service, string implementation, string? lifetime, string role, int line, string path = Startup,
        IReadOnlyList<DiRegistrationParameter>? parameters = null, string? key = null, string project = App, IReadOnlyList<SourceLocation>? through = null) =>
        new(id, service, service, implementation, DiRegistrationKinds.Type, lifetime, key, "Add" + lifetime, role, At(path, line, "Add" + lifetime), through ?? [],
            "Startup.Configure", line, project, App, parameters ?? [], implementation);

    /// <summary>
    /// IClock twice (the second wins), Orders taking IClock and a missing IMailer, Cache (a singleton) taking Orders, and a Core helper's
    /// registration reached through AddCore.
    /// </summary>
    private static DiRegistrationReport Report() => new(true,
        [
            Entry(0, "Cache", "Cache", "Singleton", DiRegistrationRoles.Only, 30, parameters: [new("orders", "Orders", "Orders", DiRegistrationStatuses.Registered, [3], At(@"C:\Shop\App\Cache.cs", 3))]),
            Entry(1, "IClock", "SystemClock", "Singleton", DiRegistrationRoles.Enumerable, 10),
            Entry(2, "IClock", "FakeClock", "Singleton", DiRegistrationRoles.Wins, 11),
            Entry(3, "Orders", "Orders", "Scoped", DiRegistrationRoles.Only, 12, parameters:
            [
                new("clock", "IClock", "IClock", DiRegistrationStatuses.Registered, [1, 2], At(@"C:\Shop\App\Orders.cs", 4)),
                new("mailer", "IMailer", "IMailer", DiRegistrationStatuses.NotRegistered, [], At(@"C:\Shop\App\Orders.cs", 4), "Nothing registers IMailer."),
            ]),
            Entry(4, "IPricing", "Pricing", "Transient", DiRegistrationRoles.Only, 7, Services, project: Core, through: [At(Startup, 9, "AddCore")]),
        ],
        [
            new("IClock", DiRegistrationUseKinds.Constructor, "Orders(IClock clock)", At(@"C:\Shop\App\Orders.cs", 4)),
            new("Orders", DiRegistrationUseKinds.GetRequiredService, "provider.GetRequiredService<Orders>()", At(@"C:\Shop\App\Shell.cs", 20)),
        ],
        [
            new(DiRegistrationProblemKinds.NotRegistered, "Orders", "Orders takes IMailer mailer, and nothing registers IMailer. Resolving Orders fails.", At(@"C:\Shop\App\Orders.cs", 4), At(Startup, 12), 3),
            new(DiRegistrationProblemKinds.Captive, "Cache", "Cache is a singleton and takes Orders, which is scoped.", At(Startup, 30), At(Startup, 12), 0),
            new(DiRegistrationProblemKinds.Circular, "A", "A → B → A: each constructor asks for the next, so resolving any of them fails.", At(Startup, 40), At(Startup, 41)),
            new(DiRegistrationProblemKinds.Duplicate, "IClock", "IClock → FakeClock (Singleton) is registered again the same way.", At(Startup, 11), At(Startup, 10)),
            new(DiRegistrationProblemKinds.Unused, "IPricing", "Nothing in the solution asks for IPricing.", At(Services, 7)),
        ],
        [new("App", App), new("Core", Core)], ["Scan at Startup.cs:50 registers by scanning"], 1200);

    private sealed class Host : IDiRegistrationsHost
    {
        public string? WorkspacePath { get; set; } = @"C:\Shop\Shop.sln";
        public DiRegistrationReport Answer = Report();
        public int Asked;
        /// <summary>When set, the search waits for it, as a slow worker would.</summary>
        public TaskCompletionSource<DiRegistrationReport>? Pending;

        public Task<DiRegistrationReport> FindDiRegistrationsAsync(DiRegistrationRequest request, CancellationToken token)
        {
            Asked++;
            return Pending is { } pending ? pending.Task.WaitAsync(token) : Task.FromResult(Answer);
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

        public string Status = "";
        public void ShowStatus(string status) => Status = status;
        public int OverlayChanges;
        public void DiRegistrationsOverlayChanged() => OverlayChanges++;
    }

    private static async Task<(DiRegistrationsViewModel Model, Host Host)> OpenedAsync()
    {
        var host = new Host();
        var model = new DiRegistrationsViewModel(host);
        await model.OpenCommand.ExecuteAsync(null);
        return (model, host);
    }

    [Fact]
    public async Task TheListFillsInGroupsOfOneServiceEach()
    {
        var (model, host) = await OpenedAsync();
        Assert.True(model.IsOpen);
        Assert.Equal(1, host.OverlayChanges);
        Assert.False(model.IsBusy);
        Assert.Null(model.Message);
        Assert.Equal(["Cache", "IClock", "IClock", "Orders", "IPricing"], model.Rows.Select(row => row.Group));
        Assert.Equal(["SystemClock", "FakeClock"], model.Rows.Where(row => row.Group == "IClock").Select(row => row.Implementation));
        Assert.Equal(["also returned by IEnumerable<T>", "wins for a single resolve"], model.Rows.Where(row => row.Group == "IClock").Select(row => row.RoleText));
        Assert.Equal("through AddCore", model.Rows.Single(row => row.Service == "IPricing").ThroughText);
        Assert.Equal("Startup.cs:10", model.Rows[1].Where);
        Assert.StartsWith("5 registrations of 4 services, 5 problems", model.Summary, StringComparison.Ordinal);
        Assert.Equal(["Scan at Startup.cs:50 registers by scanning"], model.Limits);
        Assert.Equal(["All projects", "App", "Core"], model.Projects.Select(project => project.Label));
    }

    [Fact]
    public async Task TheFilterAndBothDropdownsNarrowTheListWithoutAskingAgain()
    {
        var (model, host) = await OpenedAsync();
        model.Filter = "clock";
        Assert.Equal(["SystemClock", "FakeClock"], model.Rows.Select(row => row.Implementation));
        model.Filter = "fake";
        Assert.Equal(["FakeClock"], model.Rows.Select(row => row.Implementation));
        model.Filter = "";

        model.SelectedLifetime = "Scoped";
        Assert.Equal(["Orders"], model.Rows.Select(row => row.Service));
        model.SelectedLifetime = DiRegistrationsViewModel.AllLifetimes;

        // A project shows what is registered in it, and what it registers through helpers in other projects.
        model.SelectedProject = model.Projects.Single(project => project.Label == "Core");
        Assert.Equal(["IPricing"], model.Rows.Select(row => row.Service));
        model.SelectedProject = model.Projects.Single(project => project.Label == "App");
        Assert.Equal(5, model.Rows.Count);

        model.Filter = "nothing like it";
        Assert.True(model.IsEmpty);
        Assert.Equal("No registration matches the filter.", model.EmptyText);
        Assert.Equal(1, host.Asked);
    }

    [Fact]
    public async Task TheDetailsTreeResolvesEachParameterAndOpensTheWinnersConstructor()
    {
        var (model, _) = await OpenedAsync();
        model.SelectedRow = model.Rows.Single(row => row.Service == "Cache");
        var orders = Assert.Single(model.Parameters);
        Assert.Equal(("Orders orders", "Orders · scoped"), (orders.Text, orders.Detail));
        Assert.Equal([("IClock clock", "FakeClock · singleton", false), ("IMailer mailer", "not registered", true)],
            orders.Children.Select(child => (child.Text, child.Detail, child.IsMissing)));
        Assert.Equal("Nothing registers IMailer.", orders.Children[1].Note);
        Assert.Empty(orders.Children[0].Children);

        model.SelectedRow = model.Rows.Single(row => row.Service == "Orders");
        Assert.Equal(["provider.GetRequiredService<Orders>()"], model.UsedBy.Select(use => use.Display));
        Assert.Equal("GetRequiredService", model.UsedBy[0].Kind);

        model.SelectedRow = model.Rows.Single(row => row.Service == "IPricing");
        Assert.Empty(model.Parameters);
        Assert.Empty(model.UsedBy);
        Assert.Equal("through AddCore", Assert.Single(model.Through).Text);
    }

    [Fact]
    public async Task ACycleIsNotOpenedAgain()
    {
        var host = new Host
        {
            Answer = new(true,
            [
                Entry(0, "IA", "A", "Singleton", DiRegistrationRoles.Only, 1, parameters: [new("b", "IB", "IB", DiRegistrationStatuses.Registered, [1])]),
                Entry(1, "IB", "B", "Singleton", DiRegistrationRoles.Only, 2, parameters: [new("a", "IA", "IA", DiRegistrationStatuses.Registered, [0])]),
            ], [], [], [new("App", App)], []),
        };
        var model = new DiRegistrationsViewModel(host);
        await model.OpenCommand.ExecuteAsync(null);
        model.SelectedRow = model.Rows[0];
        var b = Assert.Single(model.Parameters);
        var a = Assert.Single(b.Children);
        Assert.EndsWith("cycle", a.Detail, StringComparison.Ordinal);
        Assert.Empty(a.Children);
    }

    [Fact]
    public async Task GoingToARowClosesTheOverlayAndKeepsItsList()
    {
        var (model, host) = await OpenedAsync();
        model.Filter = "clock";
        model.SelectedRow = model.Rows[1];
        await model.GoToCommand.ExecuteAsync(model.SelectedRow);
        Assert.Equal((Startup, 11, 9), host.Navigated);
        Assert.False(model.IsOpen);

        await model.OpenCommand.ExecuteAsync(null);
        Assert.True(model.IsOpen);
        Assert.Equal(1, host.Asked);
        Assert.Equal("clock", model.Filter);
        Assert.Equal("FakeClock", model.SelectedRow?.Implementation);

        await model.GoToCommand.ExecuteAsync(model.UsedBy[0]);
        Assert.Equal((@"C:\Shop\App\Orders.cs", 4, 9), host.Navigated);
        await model.GoToCommand.ExecuteAsync(new DiRegistrationLink("there", At(Services, 7)));
        Assert.Equal((Services, 7, 9), host.Navigated);
    }

    [Fact]
    public async Task RefreshAsksAgainAndAnotherSolutionIsAskedForOnOpen()
    {
        var (model, host) = await OpenedAsync();
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(2, host.Asked);
        model.CloseCommand.Execute(null);
        host.WorkspacePath = @"C:\Other\Other.sln";
        await model.OpenCommand.ExecuteAsync(null);
        Assert.Equal(3, host.Asked);
    }

    [Fact]
    public async Task TheProblemsTabListsEachKindAndPossiblyUnusedStartsCollapsed()
    {
        var (model, host) = await OpenedAsync();
        Assert.Equal(["Not registered (1)", "Captive dependencies (1)", "Circular (1)", "Registered twice the same way (1)", "Possibly unused (1)"],
            model.Problems.Select(group => group.Title));
        Assert.Equal([true, true, true, true, false], model.Problems.Select(group => group.IsExpanded));
        Assert.Equal("Problems (4)", model.ProblemsHeader);
        var missing = model.Problems[0].Items[0];
        Assert.Equal(("Orders.cs:4", "Startup.cs:12"), (missing.Here.Text, missing.There?.Text));
        await model.GoToCommand.ExecuteAsync(missing.There);
        Assert.Equal((Startup, 12, 9), host.Navigated);
        Assert.Equal("Startup.cs:41", model.Problems[2].Items[0].There?.Text);
        Assert.Null(model.Problems[4].Items[0].There);
    }

    [Fact]
    public async Task AnOldWorkersRestartStatusIsShownAsAMessage()
    {
        var host = new Host { Answer = new(false, [], [], [], [], [], Status: "This language worker cannot list service registrations. Restart the language service.") };
        var model = new DiRegistrationsViewModel(host);
        await model.OpenCommand.ExecuteAsync(null);
        Assert.Equal("This language worker cannot list service registrations. Restart the language service.", model.Message);
        Assert.Empty(model.Rows);
        Assert.Empty(model.Problems);
    }

    [Fact]
    public async Task WithoutASolutionNothingOpens()
    {
        var host = new Host { WorkspacePath = null };
        var model = new DiRegistrationsViewModel(host);
        await model.OpenCommand.ExecuteAsync(null);
        Assert.False(model.IsOpen);
        Assert.Equal(0, host.Asked);
        Assert.Equal("Open a solution or project to list its service registrations.", host.Status);
    }

    [Fact]
    public async Task AnAnswerForASupersededSearchIsDropped()
    {
        var host = new Host { Pending = new() };
        var model = new DiRegistrationsViewModel(host);
        var first = model.OpenCommand.ExecuteAsync(null);
        Assert.True(model.IsBusy);
        model.CloseCommand.Execute(null);
        await first;
        Assert.False(model.IsBusy);
        host.Pending.SetResult(Report());
        Assert.Empty(model.Rows);
    }

    [Fact]
    public async Task CopyListCopiesTheVisibleRowsAsTabSeparatedText()
    {
        var (model, host) = await OpenedAsync();
        model.Filter = "clock";
        model.CopyListCommand.Execute(null);
        var lines = host.Copied!.TrimEnd('\n').Split('\n');
        Assert.Equal("Service\tImplementation\tLifetime\tKey\tRole\tFile\tLine\tComposition", lines[0]);
        Assert.Equal($"IClock\tFakeClock\tSingleton\t\twins for a single resolve\t{Startup}\t11\tStartup.Configure", lines[2]);
        Assert.Equal(3, lines.Length);
        Assert.Equal("Copied 2 registrations", host.Status);
    }
}

/// <summary>The shell's side: the palette entry and the refusal without a solution.</summary>
public sealed class DiRegistrationsShellTests
{
    [Fact]
    public async Task ThePaletteOffersServiceRegistrationsUnderCode()
    {
        await using var test = new ShellTestContext();
        test.Shell.CommandPaletteCommand.Execute(null);
        test.Shell.Palette.Query = ">service registrations";
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Service registrations…" && entry.Category == "Code");
    }

    [Fact]
    public async Task WithoutASolutionTheStatusBarSaysWhatToOpen()
    {
        await using var test = new ShellTestContext();
        await test.Shell.DiRegistrations.OpenCommand.ExecuteAsync(null);
        Assert.False(test.Shell.DiRegistrations.IsOpen);
        Assert.False(test.Shell.Designer.IsOverlayOpen);
        Assert.Equal("Open a solution or project to list its service registrations.", test.Shell.Status);
    }
}
