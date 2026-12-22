using WpfStudio.App.Features.EfMigrations;
using WpfStudio.Contracts;
using WpfStudio.Workspace.EfMigrations;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Tools > EF Core migrations against a fake host that stands in for the shell and for <c>dotnet ef</c>: it records each command
/// line and answers with the tool's own output, so no test runs the tool or reaches a database.
/// </summary>
public sealed class EfMigrationsViewModelTests : IDisposable
{
    private const string Version = "Entity Framework Core .NET Command-line Tools\n9.0.1\n";
    private const string OneContext = "Build started...\nBuild succeeded.\n[\n  {\n    \"fullName\": \"Shop.Data.ShopContext\",\n    \"safeName\": \"ShopContext\",\n    \"name\": \"ShopContext\"\n  }\n]\n";
    private const string TwoContexts = "Build started...\nBuild succeeded.\n[\n  {\n    \"fullName\": \"Shop.Data.ShopContext\",\n    \"safeName\": \"ShopContext\",\n    \"name\": \"ShopContext\"\n  },\n  {\n    \"fullName\": \"Shop.Data.AuditContext\",\n    \"safeName\": \"AuditContext\",\n    \"name\": \"AuditContext\"\n  }\n]\n";

    private readonly string _root = Directory.CreateTempSubdirectory("wpfstudio-efmigrations-").FullName;
    private readonly string _data;
    private readonly string _web;
    private readonly Host _host;
    private readonly EfMigrationsViewModel _window;

    public EfMigrationsViewModelTests()
    {
        // A manifest that lists no tool, so Install does not create one and the walk up from the temp folder stops here.
        Directory.CreateDirectory(Path.Combine(_root, ".config"));
        File.WriteAllText(Path.Combine(_root, ".config", "dotnet-tools.json"), "{\n  \"version\": 1,\n  \"isRoot\": true,\n  \"tools\": {}\n}\n");
        _data = Path.Combine(_root, "Shop.Data", "Shop.Data.csproj");
        _web = Path.Combine(_root, "Shop.Web", "Shop.Web.csproj");
        var dataFolder = Path.GetDirectoryName(_data)!;
        WorkspaceProject[] projects =
        [
            new("web", "Shop.Web", _web, "net9.0", null, true, [], Dependencies: [new ProjectDependency("Package", "Microsoft.EntityFrameworkCore.Design", "9.0.1")]),
            new("data", "Shop.Data", _data, "net9.0", null, false,
                [new WorkspaceFile(Path.Combine(dataFolder, "Migrations", "20240101120000_Initial.cs"), "20240101120000_Initial.cs", "Compile"),
                 new WorkspaceFile(Path.Combine(dataFolder, "Entities", "Order.cs"), "Order.cs", "Compile"),
                 new WorkspaceFile(Path.Combine(dataFolder, "obj", "Generated.cs"), "Generated.cs", "Compile", IsGenerated: true)],
                Dependencies: [new ProjectDependency("Package", "Microsoft.EntityFrameworkCore.SqlServer", "9.0.1")]),
            new("core", "Shop.Core", Path.Combine(_root, "Shop.Core", "Shop.Core.csproj"), "net9.0", null, false, []),
            new("tools", "Shop.Tools", Path.Combine(_root, "Shop.Tools", "Shop.Tools.csproj"), "net9.0", null, false, [],
                Dependencies: [new ProjectDependency("Package", "Microsoft.EntityFrameworkCore.Tools", "9.0.1")]),
        ];
        _host = new Host(Path.Combine(_root, "Shop.sln"), projects);
        _host.Migrations.AddRange([new("20240101120000_Initial", "Initial", true), new("20240301090000_AddOrders", "AddOrders", true)]);
        _window = new EfMigrationsViewModel(_host);
    }

    public void Dispose() => Directory.Delete(_root, true);

    /// <summary>The switches every command of these tests ends with: the two projects, the build bar's configuration, then the tool's own.</summary>
    private string[] Tail(bool noBuild) => noBuild
        ? ["--project", _data, "--startup-project", _web, "--configuration", "Debug", "--no-build", "--no-color"]
        : ["--project", _data, "--startup-project", _web, "--configuration", "Debug", "--no-color"];

    [Fact]
    public async Task ThePaletteOffersItAndItNeedsASolution()
    {
        await using var test = new ShellTestContext();
        test.Shell.CommandPaletteCommand.Execute(null);
        test.Shell.Palette.Query = ">ef core migrations";
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "EF Core migrations" && entry.Category == "Tools");

        test.Shell.OpenEfMigrationsCommand.Execute(null);

        Assert.False(test.Shell.EfMigrations.IsOpen);
        Assert.Equal("Open a solution to manage its EF Core migrations", test.Shell.Status);
    }

    [Fact]
    public async Task OnlyProjectsThatUseEfCoreAreOfferedAndTheFirstListBuildsOnce()
    {
        await _window.OpenAsync(null);

        Assert.True(_window.IsOpen);
        Assert.True(_host.OverlayOpen);
        // Shop.Web has only the design package and Shop.Tools only the tools package: neither holds a context.
        Assert.Equal(["Shop.Data"], _window.Projects.Select(project => project.Name));
        Assert.Equal(["Shop.Web"], _window.StartupProjects.Select(project => project.Name));
        Assert.Equal("Shop.Web", _window.SelectedStartupProject!.Name);
        Assert.True(_window.IsToolReady);
        Assert.Equal("dotnet-ef 9.0.1, global tool", _window.ToolText);
        Assert.False(_window.ShowsContext);
        Assert.Equal(
        [
            "ef --version",
            string.Join(" ", ["ef", "dbcontext", "list", "--json", .. Tail(noBuild: false)]),
            string.Join(" ", ["ef", "migrations", "list", "--json", .. Tail(noBuild: true)]),
        ], _host.Commands.Select(command => string.Join(" ", command.Arguments)));
        Assert.False(_host.Commands[0].Exclusive);
        Assert.True(_host.Commands[1].Exclusive);
        Assert.Equal(["AddOrders", "Initial", EfMigrationsRow.EmptyDatabaseText], _window.Migrations.Select(row => row.Name));
        Assert.Equal("2 migrations, newest first", _window.ListCaption);
        Assert.Equal(["Beside the other migrations (Migrations for the first)", "Entities", "Migrations"], _window.OutputFolders.Select(folder => folder.Text));
        Assert.Equal("", _window.Error);
    }

    [Fact]
    public async Task TheNameBoxRefusesADigitFirstAndAnExistingName()
    {
        await _window.OpenAsync(_data);
        _window.ShowAddCommand.Execute(null);
        Assert.True(_window.IsAdding);

        _window.NewMigrationName = "1Bad";
        Assert.Equal("A migration name cannot start with a digit: it becomes a C# class name.", _window.NameProblem);
        Assert.False(_window.AddCommand.CanExecute(null));

        _window.NewMigrationName = "addorders";
        Assert.Equal("A migration named addorders exists already: choose another name.", _window.NameProblem);
        Assert.False(_window.AddCommand.CanExecute(null));

        _window.NewMigrationName = "Add Email";
        Assert.Equal("Use only letters, digits and underscores: the name becomes a C# class name.", _window.NameProblem);

        _window.NewMigrationName = "AddCustomerEmail";
        Assert.Equal("", _window.NameProblem);
        Assert.True(_window.AddCommand.CanExecute(null));
    }

    [Fact]
    public async Task AddRunsMigrationsAddIntoTheChosenFolderThenListsAgainWithABuild()
    {
        await _window.OpenAsync(_data);
        _host.Commands.Clear();
        _window.ShowAddCommand.Execute(null);
        _window.NewMigrationName = "AddCustomerEmail";
        _window.OutputFolder = _window.OutputFolders.Single(folder => folder.Text == "Migrations");

        await _window.AddCommand.ExecuteAsync(null);

        Assert.Equal(["ef", "migrations", "add", "AddCustomerEmail", "--output-dir", "Migrations", "--json", .. Tail(noBuild: true)], _host.Commands[0].Arguments);
        Assert.StartsWith("dotnet ef migrations add AddCustomerEmail --output-dir Migrations --json --project ", _host.Commands[0].CommandLine, StringComparison.Ordinal);
        // The new migration is not compiled yet, so the list after it builds.
        Assert.Equal(["ef", "migrations", "list", "--json", .. Tail(noBuild: false)], _host.Commands[1].Arguments);
        Assert.False(_window.IsAdding);
        Assert.Equal("AddCustomerEmail", _window.Migrations[0].Name);
        Assert.Equal("Added the migration AddCustomerEmail. Update the database to apply it.", _window.Status);
    }

    [Fact]
    public async Task UpdatingToAnOlderMigrationAsksFirstThenRunsDatabaseUpdate()
    {
        await _window.OpenAsync(_data);
        _host.Commands.Clear();
        _window.SelectedMigration = _window.Migrations.Single(row => row.Name == "Initial");

        _host.Confirms = false;
        await _window.UpdateDatabaseCommand.ExecuteAsync(null);
        Assert.Equal("Revert the database", Assert.Single(_host.Asked).Title);
        Assert.Contains("the migration applied after it", _host.Asked[0].Message, StringComparison.Ordinal);
        Assert.Empty(_host.Commands);

        _host.Confirms = true;
        await _window.UpdateDatabaseCommand.ExecuteAsync(null);
        Assert.Equal(["ef", "database", "update", "20240101120000_Initial", .. Tail(noBuild: true)], _host.Commands[0].Arguments);
        Assert.Equal("The database is at Initial now.", _window.Status);

        _host.Commands.Clear();
        _window.SelectedMigration = _window.Migrations.Single(row => row.IsEmptyDatabase);
        await _window.UpdateDatabaseCommand.ExecuteAsync(null);
        Assert.Equal(["ef", "database", "update", "0", .. Tail(noBuild: true)], _host.Commands[0].Arguments);
        Assert.Equal("The database has no migration applied now.", _window.Status);
    }

    [Fact]
    public async Task ScriptWritesAnIdempotentScriptFromTheEmptyDatabaseAndOpensIt()
    {
        await _window.OpenAsync(_data);
        _host.Commands.Clear();
        _window.ShowScriptCommand.Execute(null);
        Assert.Equal([EfMigrationsRow.EmptyDatabaseText, "Initial", "AddOrders"], _window.ScriptFromChoices.Select(row => row.Name));
        Assert.True(_window.ScriptFrom!.IsEmptyDatabase);
        Assert.Equal("AddOrders", _window.ScriptTo!.Name);
        var script = Path.Combine(_root, "Shop.Data", "Start-to-AddOrders.sql");
        _host.ScriptPath = script;

        await _window.ScriptCommand.ExecuteAsync(null);

        Assert.Equal(script, _host.SuggestedScriptPath);
        Assert.Equal(["ef", "migrations", "script", "0", "20240301090000_AddOrders", "--idempotent", "--output", script, .. Tail(noBuild: true)], Assert.Single(_host.Commands).Arguments);
        Assert.False(_window.IsOpen);
        Assert.Equal([script], _host.Opened);
    }

    [Fact]
    public async Task AnUnreachableDatabaseStillListsTheMigrationsAndSaysWhy()
    {
        _host.Unreachable = true;

        await _window.OpenAsync(_data);

        Assert.Equal(["AddOrders", "Initial", EfMigrationsRow.EmptyDatabaseText], _window.Migrations.Select(row => row.Name));
        Assert.All(_window.Migrations, row => Assert.Null(row.Applied));
        Assert.Equal("The database could not be reached, so the list does not show which migrations are applied: Login failed for the configured user.", _window.Notice);
        Assert.Equal("", _window.Error);
    }

    [Fact]
    public async Task AMissingToolOffersALocalInstallOfTheProjectsMajorVersion()
    {
        _host.ToolInstalled = false;

        await _window.OpenAsync(_data);

        Assert.True(_window.IsToolMissing);
        Assert.Empty(_window.Migrations);
        Assert.Equal("9.*", _window.InstallVersion!.Version);
        Assert.Equal(["9.*", null], _window.InstallVersions.Select(choice => choice.Version));
        Assert.Equal("", _window.Error);

        await _window.InstallToolCommand.ExecuteAsync(null);

        // The folder has a manifest, so no new one is made.
        Assert.Contains(_host.Commands, command => command.Arguments.SequenceEqual(["tool", "install", "dotnet-ef", "--local", "--version", "9.*"]));
        Assert.DoesNotContain(_host.Commands, command => command.Arguments.SequenceEqual(["new", "tool-manifest"]));
        Assert.True(_window.IsToolReady);
        Assert.Equal(3, _window.Migrations.Count);
    }

    [Fact]
    public async Task AFailedBuildIsOneSentenceThatPointsAtOutput()
    {
        _host.BuildFails = true;

        await _window.OpenAsync(_data);

        Assert.Equal("The build failed: fix its errors and try again. Details in Output.", _window.Error);
        Assert.True(_host.OutputShown);
        Assert.Empty(_window.Migrations);
        Assert.False(_window.IsRunning);
    }

    [Fact]
    public async Task ChangingTheContextDropsTheOldListSoNothingActsOnItWhenTheNewOneFails()
    {
        _host.ContextsOutput = TwoContexts;
        await _window.OpenAsync(_data);
        Assert.True(_window.ShowsContext);
        Assert.Equal("ShopContext", _window.SelectedContext!.SafeName);
        Assert.Equal(["AddOrders", "Initial", EfMigrationsRow.EmptyDatabaseText], _window.Migrations.Select(row => row.Name));
        _window.SelectedMigration = _window.Migrations[1];
        Assert.True(_window.RemoveLastCommand.CanExecute(null));
        _host.ListFailsFor = "AuditContext";

        _window.SelectedContext = _window.Contexts.Single(context => context.SafeName == "AuditContext");
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (_window.IsRunning && DateTime.UtcNow < deadline) await Task.Delay(10);

        Assert.False(_window.IsRunning);
        Assert.Empty(_window.Migrations);
        Assert.Null(_window.SelectedMigration);
        Assert.False(_window.RemoveLastCommand.CanExecute(null));
        Assert.False(_window.UpdateDatabaseCommand.CanExecute(null));
        Assert.Contains(_host.Commands, command => command.Arguments.Take(3).SequenceEqual(["ef", "migrations", "list"]) && command.Arguments.Contains("AuditContext"));
        Assert.DoesNotContain(_host.Commands, command => command.Arguments.Take(3).SequenceEqual(["ef", "migrations", "remove"]));
    }

    /// <summary>The shell's side of the window, with <c>dotnet ef</c> answered from a list of migrations it keeps.</summary>
    private sealed class Host(string workspacePath, IReadOnlyList<WorkspaceProject> projects) : IEfMigrationsHost
    {
        public List<EfMigrationsCommand> Commands { get; } = [];
        public List<EfMigrationsMigration> Migrations { get; } = [];
        public List<(string Title, string Message)> Asked { get; } = [];
        public List<string> Opened { get; } = [];
        public bool Confirms { get; set; } = true;
        public bool ToolInstalled { get; set; } = true;
        public bool Unreachable { get; set; }
        public bool BuildFails { get; set; }
        public string ContextsOutput { get; set; } = OneContext;
        /// <summary>The context whose migrations cannot be listed, as when its database settings are broken.</summary>
        public string? ListFailsFor { get; set; }
        public bool OverlayOpen { get; private set; }
        public bool OutputShown { get; private set; }
        public string? ScriptPath { get; set; }
        public string? SuggestedScriptPath { get; private set; }

        public string? WorkspacePath => workspacePath;
        public IReadOnlyList<WorkspaceProject> WorkspaceProjects => projects;
        public WorkspaceProject? StartupProject => projects[0];
        public string? ActiveDocumentProject => null;
        public IReadOnlyList<string> Configurations => ["Debug", "Release"];
        public string Configuration => "Debug";

        public Task<IReadOnlyList<string>> TargetFrameworksAsync(WorkspaceProject project, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>(["net9.0"]);

        public Task<EfMigrationsRun?> RunAsync(EfMigrationsCommand command, CancellationToken cancel)
        {
            Commands.Add(command);
            return Task.FromResult<EfMigrationsRun?>(Answer(command.Arguments));
        }

        private EfMigrationsRun Answer(IReadOnlyList<string> arguments)
        {
            var words = string.Join(" ", arguments.Take(3));
            if (words.StartsWith("ef --version", StringComparison.Ordinal))
                return ToolInstalled ? Done(Version) : new(1, false, "Could not execute because the specified command or file was not found.\nPossible reasons for this include:\n  * You misspelled a built-in dotnet command.\n");
            if (words == "tool install dotnet-ef")
            {
                ToolInstalled = true;
                return Done("Tool 'dotnet-ef' (version '9.0.1') was successfully installed.");
            }
            if (BuildFails && !arguments.Contains("--no-build")) return new(1, false, "Build started...\nBuild failed. Use dotnet build to see the errors.\n");
            if (words == "ef dbcontext list") return Done(ContextsOutput);
            if (words == "ef migrations list" && ListFailsFor is { } failing && arguments.SkipWhile(word => word != "--context").Skip(1).FirstOrDefault() == failing)
                return new(1, false, "Build started...\nBuild succeeded.\nUnable to create a 'DbContext' of type '" + failing + "'.\n");
            if (words == "ef migrations list") return Done(MigrationsJson());
            if (words == "ef migrations add")
            {
                Migrations.Add(new("20240405100000_" + arguments[3], arguments[3], false));
                return Done("Build started...\nBuild succeeded.\n{\n  \"migrationFile\": \"missing.cs\"\n}\n");
            }
            if (words == "ef database update" || words == "ef migrations script") return Done("Build started...\nBuild succeeded.\nDone.\n");
            throw new InvalidOperationException("Unexpected command: " + string.Join(" ", arguments));
        }

        private string MigrationsJson()
        {
            var rows = Migrations.Select(migration => "  {\n    \"id\": \"" + migration.Id + "\",\n    \"name\": \"" + migration.Name + "\",\n    \"safeName\": \"" + migration.Name
                + "\",\n    \"applied\": " + (Unreachable ? "null" : migration.Applied == true ? "true" : "false") + "\n  }");
            var warning = Unreachable
                ? "An error occurred while accessing the database. Continuing without the information provided by the database. Error: Login failed for the configured user.\n"
                : "";
            return "Build started...\nBuild succeeded.\n" + warning + "[\n" + string.Join(",\n", rows) + "\n]\n";
        }

        private static EfMigrationsRun Done(string output) => new(0, false, output);

        public Task<string?> PickScriptPathAsync(string suggestedPath)
        {
            SuggestedScriptPath = suggestedPath;
            return Task.FromResult(ScriptPath);
        }

        public Task<bool> ConfirmAsync(string title, string message)
        {
            Asked.Add((title, message));
            return Task.FromResult(Confirms);
        }

        public Task OpenFileAsync(string path)
        {
            Opened.Add(path);
            return Task.CompletedTask;
        }

        public void ShowOutput() => OutputShown = true;
        public void OverlayChanged(bool open) => OverlayOpen = open;
    }
}
