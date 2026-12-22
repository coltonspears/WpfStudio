using System.ComponentModel;
using WpfStudio.App.Features.UserSecrets;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects.UserSecrets;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The user secrets overlay against a fake host, a project on disk and a temporary secrets root: these tests never read or
/// write the user secrets folder of the machine they run on.
/// </summary>
public sealed class UserSecretsViewModelTests : IDisposable
{
    private const string Id = "shop-tests-id";
    private const string ProjectWithoutId = "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <PropertyGroup>\r\n    <OutputType>WinExe</OutputType>\r\n    <TargetFramework>net10.0-windows</TargetFramework>\r\n  </PropertyGroup>\r\n</Project>\r\n";
    private static readonly string ProjectWithId = ProjectWithoutId.Replace("</TargetFramework>\r\n", $"</TargetFramework>\r\n    <UserSecretsId>{Id}</UserSecretsId>\r\n", StringComparison.Ordinal);

    // Values that must never appear in a status, an error, a dialog or a review title.
    private const string DbPassword = "Pa55-db-hunter2";
    private const string JwtSecret = "q8ZrT2vYx7LpW3nK9sDf4Hj6Gm1Bc5Xe0Ra";
    private const string NewSecret = "fresh-value-9f8e7d";

    private readonly string _folder = Directory.CreateTempSubdirectory("wpfstudio-usersecrets-").FullName;
    private readonly string _secretsRoot;
    private readonly string _projectPath;
    private readonly Host _host;
    private readonly FakeDesktop _clipboard = new();
    private readonly List<string> _statuses = [];
    private UserSecretsViewModel _secrets = null!;

    public UserSecretsViewModelTests()
    {
        _secretsRoot = Path.Combine(_folder, "profile", "UserSecrets");
        var projectFolder = Directory.CreateDirectory(Path.Combine(_folder, "Shop App")).FullName;
        _projectPath = Path.Combine(projectFolder, "Shop.csproj");
        _host = new Host([new("shop", "Shop", _projectPath, "net10.0-windows", null, true, [])]);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private string SecretsPath => Path.Combine(_secretsRoot, Id, "secrets.json");
    private string AppSettingsPath => Path.Combine(Path.GetDirectoryName(_projectPath)!, "appsettings.json");

    private async Task OpenAsync(string projectText, string? secrets = null, string? appSettings = null, UserSecretsStore? store = null)
    {
        File.WriteAllText(_projectPath, projectText);
        if (secrets is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SecretsPath)!);
            File.WriteAllText(SecretsPath, secrets);
        }
        if (appSettings is not null) File.WriteAllText(AppSettingsPath, appSettings);
        _secrets = new(_host, _clipboard, store ?? new UserSecretsStore(new UserSecretsLocation(_secretsRoot)));
        _secrets.PropertyChanged += RecordStatus;
        await _secrets.OpenAsync(_projectPath);
    }

    private void RecordStatus(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(UserSecretsViewModel.Status) or nameof(UserSecretsViewModel.AddError) or nameof(UserSecretsViewModel.FileProblem) or nameof(UserSecretsViewModel.LoadError))
            _statuses.Add(e.PropertyName switch
            {
                nameof(UserSecretsViewModel.Status) => _secrets.Status,
                nameof(UserSecretsViewModel.AddError) => _secrets.AddError,
                nameof(UserSecretsViewModel.FileProblem) => _secrets.FileProblem,
                _ => _secrets.LoadError,
            });
    }

    private UserSecretsRowViewModel Row(string key) => _secrets.Rows.Single(row => row.Key == key);

    private IReadOnlyList<UserSecretsPair> SecretsOnDisk() => UserSecretsJson.Parse(File.ReadAllText(SecretsPath), "secrets.json").Pairs;

    [Fact]
    public async Task AProjectWithoutAnIdOffersEnableAndEnablingAddsTheProperty()
    {
        await OpenAsync(ProjectWithoutId);

        Assert.True(_secrets.IsOpen);
        Assert.True(_secrets.NeedsId);
        Assert.False(_secrets.ShowsTable);
        Assert.True(_secrets.PackageMissing);
        Assert.Contains("Microsoft.Extensions.Configuration.UserSecrets", _secrets.PackageNote);

        await _secrets.EnableCommand.ExecuteAsync(null);

        Assert.Empty(_host.Errors);
        var change = Assert.Single(Assert.Single(_host.Reviewed));
        Assert.Equal(_projectPath, change.Path);
        var project = File.ReadAllText(_projectPath);
        Assert.Matches("<UserSecretsId>[0-9a-f-]{36}</UserSecretsId>\r\n", project);
        Assert.Equal(project, change.After);
        Assert.Contains(_projectPath, _host.Written.Select(written => written.ProjectPath));
        Assert.False(_secrets.NeedsId);
        Assert.True(_secrets.ShowsTable);
        Assert.True(Guid.TryParse(_secrets.Id, out _));
        // Enabling writes no secrets file; the first Save does.
        Assert.False(Directory.Exists(Path.Combine(_secretsRoot, _secrets.Id)));
    }

    [Fact]
    public async Task ADeclinedReviewLeavesTheProjectAlone()
    {
        _host.Accept = false;
        await OpenAsync(ProjectWithoutId);

        await _secrets.EnableCommand.ExecuteAsync(null);

        Assert.Equal(ProjectWithoutId, File.ReadAllText(_projectPath));
        Assert.True(_secrets.NeedsId);
    }

    [Fact]
    public async Task AddEditDeleteAndSaveRoundTripTheFile()
    {
        await OpenAsync(ProjectWithId, "{\n  \"Db\": { \"Password\": \"" + DbPassword + "\" },\n  \"Smtp:Host\": \"mail\"\n}\n");
        Assert.Equal(["Db:Password", "Smtp:Host"], _secrets.Rows.Select(row => row.Key));
        Assert.False(_secrets.HasChanges);

        _secrets.NewKey = "Api:Key";
        _secrets.NewValue = NewSecret;
        _secrets.AddCommand.Execute(null);
        Row("Smtp:Host").Value = "smtp.example.com";
        _secrets.DeleteCommand.Execute(Row("Db:Password"));
        Assert.True(_secrets.HasChanges);
        Assert.Equal(["Api:Key", "Smtp:Host"], _secrets.Rows.Select(row => row.Key));

        await _secrets.SaveCommand.ExecuteAsync(null);

        Assert.Empty(_host.Errors);
        Assert.Equal([new UserSecretsPair("Smtp:Host", "smtp.example.com"), new("Api:Key", NewSecret)], SecretsOnDisk());
        Assert.Contains("\"Smtp:Host\": \"smtp.example.com\"", File.ReadAllText(SecretsPath));
        Assert.False(_secrets.HasChanges);

        // Undo brings the deleted secret back until the overlay closes; saving writes it again.
        Assert.True(_secrets.UndoDeleteCommand.CanExecute(null));
        _secrets.UndoDeleteCommand.Execute(null);
        Assert.True(_secrets.HasChanges);
        await _secrets.SaveCommand.ExecuteAsync(null);
        Assert.Contains(new UserSecretsPair("Db:Password", DbPassword), SecretsOnDisk());
        Assert.Contains(SecretsPath, _host.Written.SelectMany(written => written.Paths));
    }

    [Fact]
    public async Task TheFirstSaveCreatesTheFileUnderTheGivenRoot()
    {
        await OpenAsync(ProjectWithId);
        Assert.True(_secrets.ShowsTable);
        Assert.True(_secrets.IsEmpty);

        _secrets.NewKey = " Jwt : Secret ";
        _secrets.NewValue = JwtSecret;
        _secrets.AddCommand.Execute(null);
        await _secrets.SaveCommand.ExecuteAsync(null);

        Assert.Equal([new UserSecretsPair("Jwt:Secret", JwtSecret)], SecretsOnDisk());
        Assert.Equal(SecretsPath, _secrets.SecretsPath);
    }

    [Fact]
    public async Task ValuesAreMaskedUntilShown()
    {
        await OpenAsync(ProjectWithId, "{ \"A\": \"1\", \"B\": \"2\" }");
        var a = Row("A");
        var b = Row("B");
        Assert.False(a.IsRevealed);
        Assert.False(b.IsRevealed);

        a.ToggleShowCommand.Execute(null);
        Assert.True(a.IsRevealed);
        Assert.False(b.IsRevealed);
        Assert.Equal("Hide", a.ShowLabel);

        _secrets.ShowAll = true;
        Assert.True(b.IsRevealed);
        _secrets.ShowAll = false;
        Assert.False(b.IsRevealed);
        Assert.True(a.IsRevealed);
        Assert.Equal(8, UserSecretsMaskedValue.Mask.Length);
    }

    [Fact]
    public async Task TheFilterMatchesKeysOnly()
    {
        await OpenAsync(ProjectWithId, "{ \"Db:Password\": \"" + DbPassword + "\", \"Smtp:Host\": \"mail\" }");

        _secrets.Filter = "smtp";
        Assert.Equal(["Smtp:Host"], _secrets.Rows.Select(row => row.Key));
        _secrets.Filter = "hunter2";
        Assert.Empty(_secrets.Rows);
        Assert.Equal("No secret matches the filter.", _secrets.EmptyText);
    }

    [Fact]
    public async Task AKeyThatWouldBeBothAValueAndASectionIsRefused()
    {
        await OpenAsync(ProjectWithId, "{ \"Smtp:Host\": \"mail\" }");

        _secrets.NewKey = "Smtp";
        _secrets.NewValue = NewSecret;
        _secrets.AddCommand.Execute(null);

        Assert.Contains("both a value and a section", _secrets.AddError);
        Assert.Single(_secrets.Rows);
        Assert.Equal(NewSecret, _secrets.NewValue);
        Assert.False(_secrets.HasChanges);
    }

    [Fact]
    public async Task CopyPutsTheValueOnTheClipboardOnlyWhenAsked()
    {
        await OpenAsync(ProjectWithId, "{ \"Db:Password\": \"" + DbPassword + "\" }");
        Assert.Empty(_clipboard.Copied);

        _secrets.CopyValueCommand.Execute(Row("Db:Password"));

        Assert.Equal([DbPassword], _clipboard.Copied);
        Assert.Equal("Copied the value of Db:Password.", _secrets.Status);
    }

    [Fact]
    public async Task AFlaggedAppSettingsValueIsMovedAndEmptiedInTheFile()
    {
        var appSettings = "{\r\n  // Signing\r\n  \"Jwt\": {\r\n    \"Issuer\": \"shop\",\r\n    \"Secret\": \"" + JwtSecret + "\"\r\n  },\r\n  \"Smtp\": { \"Host\": \"<your host>\" }\r\n}\r\n";
        await OpenAsync(ProjectWithId, "{ \"Smtp:Host\": \"mail\" }", appSettings);
        var flagged = Assert.Single(_secrets.Flagged);
        Assert.Equal("Jwt:Secret", flagged.Key);
        Assert.False(flagged.IsRevealed);
        Assert.Equal("Smtp:Host", Assert.Single(_secrets.Overridden).Key);
        Assert.Contains("Jwt:Issuer", _secrets.KeyChoices);
        Assert.DoesNotContain("Smtp:Host", _secrets.KeyChoices);

        await _secrets.MoveToSecretsCommand.ExecuteAsync(flagged);

        Assert.Empty(_host.Errors);
        var change = Assert.Single(Assert.Single(_host.Reviewed));
        Assert.Equal(AppSettingsPath, change.Path);
        Assert.Equal(appSettings.Replace(JwtSecret, "", StringComparison.Ordinal), File.ReadAllText(AppSettingsPath));
        Assert.Equal([new UserSecretsPair("Smtp:Host", "mail"), new("Jwt:Secret", JwtSecret)], SecretsOnDisk());
        Assert.Empty(_secrets.Flagged);
        Assert.Contains(_secrets.Overridden, row => row.Key == "Jwt:Secret");
        Assert.Contains(Row("Jwt:Secret"), _secrets.Rows);
    }

    [Fact]
    public async Task MovingWaitsForUnsavedTableChanges()
    {
        await OpenAsync(ProjectWithId, "{}", "{ \"Jwt\": { \"Secret\": \"" + JwtSecret + "\" } }");
        _secrets.NewKey = "Other";
        _secrets.NewValue = "1";
        _secrets.AddCommand.Execute(null);

        await _secrets.MoveToSecretsCommand.ExecuteAsync(_secrets.Flagged[0]);

        Assert.Empty(_host.Reviewed);
        Assert.Contains(JwtSecret, File.ReadAllText(AppSettingsPath));
        Assert.Contains("Save or undo", _secrets.Status);
    }

    [Fact]
    public async Task AFileChangedOnDiskIsNotOverwrittenWithoutAsking()
    {
        await OpenAsync(ProjectWithId, "{ \"A\": \"1\" }");
        Row("A").Value = "2";
        const string Elsewhere = "{ \"A\": \"changed elsewhere\" }";
        File.WriteAllText(SecretsPath, Elsewhere);

        await _secrets.SaveCommand.ExecuteAsync(null);

        Assert.True(_secrets.ChangedOnDisk);
        Assert.Equal(Elsewhere, File.ReadAllText(SecretsPath));
        Assert.True(_secrets.HasChanges);

        await _secrets.OverwriteCommand.ExecuteAsync(null);

        Assert.False(_secrets.ChangedOnDisk);
        Assert.Equal([new UserSecretsPair("A", "2")], SecretsOnDisk());
    }

    [Fact]
    public async Task ReloadAfterAChangeOnDiskShowsTheFileAfterAsking()
    {
        await OpenAsync(ProjectWithId, "{ \"A\": \"1\" }");
        Row("A").Value = "2";
        File.WriteAllText(SecretsPath, "{ \"A\": \"3\" }");
        await _secrets.SaveCommand.ExecuteAsync(null);
        _host.FakeDialogs.Confirmations.Enqueue(true);

        await _secrets.ReloadCommand.ExecuteAsync(null);

        Assert.Equal("3", Row("A").Value);
        Assert.False(_secrets.ChangedOnDisk);
        Assert.False(_secrets.HasChanges);
    }

    [Fact]
    public async Task AMalformedFileIsShownAsSuchAndNeverRewritten()
    {
        const string Broken = "{ \"A\": \"1\",, }";
        await OpenAsync(ProjectWithId, Broken);

        Assert.True(_secrets.IsMalformed);
        Assert.False(_secrets.ShowsTable);
        Assert.Contains("not valid JSON", _secrets.FileProblem);
        Assert.False(_secrets.SaveCommand.CanExecute(null));
        await _secrets.SaveCommand.ExecuteAsync(null);
        await _secrets.OverwriteCommand.ExecuteAsync(null);
        Assert.Equal(Broken, File.ReadAllText(SecretsPath));

        // Open file opens the real file in the editor, as it is.
        await _secrets.OpenFileCommand.ExecuteAsync(null);
        Assert.Equal([SecretsPath], _host.Opened);
        Assert.Equal(Broken, File.ReadAllText(SecretsPath));
        Assert.False(_secrets.IsOpen);
    }

    [Fact]
    public async Task OpenFileCreatesAnEmptyFileOnlyWhenAsked()
    {
        await OpenAsync(ProjectWithId);
        Assert.False(File.Exists(SecretsPath));

        await _secrets.OpenFileCommand.ExecuteAsync(null);

        Assert.Equal("{}", File.ReadAllText(SecretsPath).Trim());
        Assert.Equal([SecretsPath], _host.Opened);
    }

    [Fact]
    public async Task AnIdWithPathCharactersIsRefused()
    {
        await OpenAsync(ProjectWithoutId.Replace("</TargetFramework>\r\n", "</TargetFramework>\r\n    <UserSecretsId>..\\escape</UserSecretsId>\r\n", StringComparison.Ordinal));

        Assert.NotEmpty(_secrets.IdProblem);
        Assert.False(_secrets.ShowsTable);
        Assert.False(_secrets.NeedsId);
        Assert.False(Directory.Exists(_secretsRoot));
    }

    [Fact]
    public async Task ClosingAsksAboutChangesAndForgetsTheValues()
    {
        await OpenAsync(ProjectWithId, "{ \"A\": \"1\" }");
        Row("A").Value = "2";

        Assert.False(await _secrets.CloseAsync());
        Assert.True(_secrets.IsOpen);
        _host.FakeDialogs.Confirmations.Enqueue(true);
        Assert.True(await _secrets.CloseAsync());

        Assert.False(_secrets.IsOpen);
        Assert.Empty(_secrets.Rows);
        Assert.Equal([new UserSecretsPair("A", "1")], SecretsOnDisk());
    }

    [Fact]
    public async Task NoStatusErrorDialogOrReviewTitleHoldsASecretValue()
    {
        var appSettings = "{ \"Jwt\": { \"Secret\": \"" + JwtSecret + "\" }, \"ConnectionStrings\": { \"Db\": \"Server=db;Password=" + DbPassword + "\" } }";
        await OpenAsync(ProjectWithId, "{ \"Db:Password\": \"" + DbPassword + "\" }", appSettings);

        // Every path that reports something: add, refuse, copy, delete, save, a conflict, a move, reload and a malformed file.
        _secrets.NewKey = "Api:Key";
        _secrets.NewValue = NewSecret;
        _secrets.AddCommand.Execute(null);
        _secrets.NewKey = "Api:Key:Inner";
        _secrets.NewValue = NewSecret;
        _secrets.AddCommand.Execute(null);
        _secrets.CopyValueCommand.Execute(Row("Db:Password"));
        _secrets.DeleteCommand.Execute(Row("Db:Password"));
        _secrets.UndoDeleteCommand.Execute(null);
        await _secrets.SaveCommand.ExecuteAsync(null);
        File.WriteAllText(SecretsPath, "{ \"Db:Password\": \"" + DbPassword + "\", \"Api:Key\": \"" + NewSecret + "\", \"X\": \"" + JwtSecret + "\" }");
        Row("Api:Key").Value = NewSecret + "2";
        await _secrets.SaveCommand.ExecuteAsync(null);
        _host.FakeDialogs.Confirmations.Enqueue(true);
        await _secrets.ReloadCommand.ExecuteAsync(null);
        _host.FakeDialogs.Confirmations.Enqueue(true);
        foreach (var flagged in _secrets.Flagged.ToList()) await _secrets.MoveToSecretsCommand.ExecuteAsync(_secrets.Flagged.FirstOrDefault(row => row.Key == flagged.Key));
        File.WriteAllText(SecretsPath, "{ \"Db:Password\": " + DbPassword + " }");
        await _secrets.ReloadCommand.ExecuteAsync(null);
        Assert.True(_secrets.IsMalformed);

        string[] said = [.. _statuses, .. _host.Statuses, .. _host.Errors, .. _host.FakeDialogs.Confirmed.Select(asked => asked.Title + " " + asked.Message),
            .. _host.ReviewTitles, _secrets.FileProblem, _secrets.Status, _secrets.PackageNote, _secrets.FileNote, _secrets.ConfigurationNote,
            .. _secrets.Flagged.Concat(_secrets.Overridden).Select(row => row.Reason + " " + row.Detail)];
        Assert.NotEmpty(said);
        foreach (var text in said)
            foreach (var value in new[] { DbPassword, JwtSecret, NewSecret, "hunter2" })
                Assert.DoesNotContain(value, text ?? "", StringComparison.Ordinal);
        Assert.Equal([DbPassword], _clipboard.Copied);
        // Nothing was written next to the project but the emptied appsettings file and the project's own files.
        Assert.Equal(["Shop.csproj", "appsettings.json"], Directory.GetFiles(Path.GetDirectoryName(_projectPath)!).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(JwtSecret, File.ReadAllText(AppSettingsPath));
        Assert.DoesNotContain(DbPassword, File.ReadAllText(AppSettingsPath));
    }

    // ------------------------------------------------------------------ Writes in progress

    /// <summary>A store whose writes wait for the test, so it can try everything the overlay offers while one is running.</summary>
    private sealed class GatedStore(UserSecretsLocation location) : UserSecretsStore(location)
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async Task<UserSecretsSnapshot> WriteAsync(UserSecretsSnapshot basis, IReadOnlyList<UserSecretsPair> pairs, bool overwrite, CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            await Gate.Task;
            return await base.WriteAsync(basis, pairs, overwrite, cancellationToken);
        }
    }

    private const string OtherId = "tools-tests-id";

    /// <summary>A second project with secrets of its own, to switch to while a write of the first is running.</summary>
    private WorkspaceProject AddOtherProject()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "Tools")).FullName;
        var path = Path.Combine(folder, "Tools.csproj");
        File.WriteAllText(path, ProjectWithId.Replace(Id, OtherId, StringComparison.Ordinal));
        Directory.CreateDirectory(Path.Combine(_secretsRoot, OtherId));
        File.WriteAllText(Path.Combine(_secretsRoot, OtherId, "secrets.json"), "{ \"Tools:Key\": \"tools-value\" }");
        var project = new WorkspaceProject("tools", "Tools", path, "net10.0-windows", null, true, []);
        _host.Projects.Add(project);
        return project;
    }

    /// <summary>Everything that changes the table or what it shows is refused while a write runs, and the refusal is visible at once.</summary>
    private async Task TryEverythingWhileBusyAsync(WorkspaceProject other)
    {
        Assert.True(_secrets.IsBusy);
        foreach (var command in new System.Windows.Input.ICommand[] { _secrets.SaveCommand, _secrets.OverwriteCommand, _secrets.AddCommand, _secrets.DeleteCommand,
            _secrets.UndoDeleteCommand, _secrets.ReloadCommand, _secrets.EnableCommand, _secrets.OpenFileCommand, _secrets.MoveToSecretsCommand, _secrets.CloseOverlayCommand })
            Assert.False(command.CanExecute(null));

        var a = Row("A");
        a.Value = "typed during the write";
        Assert.Equal("1", a.Value);
        _secrets.NewKey = "Added";
        _secrets.NewValue = "x";
        _secrets.AddCommand.Execute(null);
        Assert.DoesNotContain(_secrets.Rows, row => row.Key == "Added");
        _secrets.DeleteCommand.Execute(Row("B"));
        Assert.Contains(_secrets.Rows, row => row.Key == "B");
        _secrets.UndoDeleteCommand.Execute(null);
        await _secrets.ReloadCommand.ExecuteAsync(null);
        Assert.False(await _secrets.CloseAsync());
        Assert.True(_secrets.IsOpen);
        _secrets.SelectedProject = other;
        Assert.Equal("Shop", _secrets.SelectedProject!.Name);
        await _secrets.OpenAsync(other.ProjectPath);
        Assert.Equal("Shop", _secrets.SelectedProject!.Name);
    }

    [Fact]
    public async Task WhileASaveRunsNothingCanChangeAndNothingIsLostOrCrossesOver()
    {
        var other = AddOtherProject();
        var store = new GatedStore(new UserSecretsLocation(_secretsRoot));
        await OpenAsync(ProjectWithId, "{ \"A\": \"1\", \"B\": \"2\", \"C\": \"3\" }", store: store);
        _secrets.DeleteCommand.Execute(Row("C"));

        var saving = _secrets.SaveCommand.ExecuteAsync(null);
        await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await TryEverythingWhileBusyAsync(other);
        store.Gate.SetResult();
        await saving.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Empty(_host.Errors);
        Assert.False(_secrets.IsBusy);
        Assert.Equal("Shop", _secrets.SelectedProject!.Name);
        Assert.Equal([new UserSecretsPair("A", "1"), new("B", "2")], SecretsOnDisk());
        Assert.Equal(["A", "B"], _secrets.Rows.Select(row => row.Key));
        Assert.False(_secrets.HasChanges);
        Assert.Equal("{ \"Tools:Key\": \"tools-value\" }", File.ReadAllText(Path.Combine(_secretsRoot, OtherId, "secrets.json")));
        // Once the write is done the table takes edits again, and Undo brings back the deleted secret.
        Row("A").Value = "after";
        Assert.Equal("after", Row("A").Value);
        Assert.True(_secrets.UndoDeleteCommand.CanExecute(null));
        Assert.True(_secrets.HasChanges);
    }

    [Fact]
    public async Task WhileAMoveRunsTheTableIsLockedFromTheReviewToTheWrite()
    {
        var other = AddOtherProject();
        var store = new GatedStore(new UserSecretsLocation(_secretsRoot));
        await OpenAsync(ProjectWithId, "{ \"A\": \"1\", \"B\": \"2\" }", "{ \"Jwt\": { \"Secret\": \"" + JwtSecret + "\" } }", store);
        _host.ReviewGate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var moving = _secrets.MoveToSecretsCommand.ExecuteAsync(_secrets.Flagged[0]);
        await _host.ReviewOpened.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await TryEverythingWhileBusyAsync(other);
        _host.ReviewGate.SetResult();
        await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await TryEverythingWhileBusyAsync(other);
        store.Gate.SetResult();
        await moving.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Empty(_host.Errors);
        Assert.Equal([new UserSecretsPair("A", "1"), new("B", "2"), new("Jwt:Secret", JwtSecret)], SecretsOnDisk());
        Assert.DoesNotContain(JwtSecret, File.ReadAllText(AppSettingsPath));
        Assert.Equal(["A", "B", "Jwt:Secret"], _secrets.Rows.Select(row => row.Key));
        Assert.False(_secrets.HasChanges);
    }

    [Fact]
    public async Task WhileEnablingRunsTheProjectCannotChange()
    {
        var other = AddOtherProject();
        await OpenAsync(ProjectWithoutId);
        _host.ReviewGate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var enabling = _secrets.EnableCommand.ExecuteAsync(null);
        await _host.ReviewOpened.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(_secrets.IsBusy);
        Assert.False(_secrets.ReloadCommand.CanExecute(null));
        _secrets.SelectedProject = other;
        Assert.Equal("Shop", _secrets.SelectedProject!.Name);
        _host.ReviewGate.SetResult();
        await enabling.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Empty(_host.Errors);
        Assert.Equal("Shop", _secrets.SelectedProject!.Name);
        Assert.True(_secrets.ShowsTable);
        Assert.DoesNotContain(OtherId, _secrets.Id);
    }

    [Fact]
    public async Task ASaveThatFinishesAfterTheWorkspaceClosedLeavesTheClosedOverlayEmpty()
    {
        var store = new GatedStore(new UserSecretsLocation(_secretsRoot));
        await OpenAsync(ProjectWithId, "{ \"A\": \"1\", \"B\": \"2\" }", store: store);
        Row("A").Value = "10";

        var saving = _secrets.SaveCommand.ExecuteAsync(null);
        await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        _secrets.WorkspaceClosed();
        store.Gate.SetResult();
        await saving.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.False(_secrets.IsOpen);
        Assert.Empty(_secrets.Rows);
        Assert.False(_secrets.HasChanges);
        Assert.Equal("", _secrets.SecretsPath);
        // The file holds what was asked to be saved; only the overlay's state was left alone.
        Assert.Equal([new UserSecretsPair("A", "10"), new("B", "2")], SecretsOnDisk());
    }

    private sealed class Host(IReadOnlyList<WorkspaceProject> projects) : IUserSecretsHost
    {
        public bool Accept { get; set; } = true;
        public List<IReadOnlyList<FileChange>> Reviewed { get; } = [];
        public List<string> ReviewTitles { get; } = [];
        public HashSet<string> Unsaved { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(string? ProjectPath, IReadOnlyList<string> Paths)> Written { get; } = [];
        public List<string> Statuses { get; } = [];
        public List<string> Errors { get; } = [];
        public List<string> Opened { get; } = [];
        public FakeDialogs FakeDialogs { get; } = new();
        public List<WorkspaceProject> Projects { get; } = [.. projects];
        public IReadOnlyList<WorkspaceProject> WorkspaceProjects => Projects;
        /// <summary>When set, the review stays open until the test completes it.</summary>
        public TaskCompletionSource? ReviewGate { get; set; }
        public TaskCompletionSource ReviewOpened { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<bool> ReviewChangesAsync(string title, IReadOnlyList<FileChange> changes, string warnings)
        {
            Reviewed.Add(changes);
            ReviewTitles.Add(title + " " + warnings);
            ReviewOpened.TrySetResult();
            if (ReviewGate is { } gate) await gate.Task;
            return Accept;
        }

        public bool HasUnsavedEdits(string path) => Unsaved.Contains(path);

        public Task FilesWrittenAsync(string? projectPath, IReadOnlyList<string> paths)
        {
            Written.Add((projectPath, paths));
            return Task.CompletedTask;
        }

        public event Action? DocumentsChanged
        {
            add { }
            remove { }
        }

        public string? WorkspacePath => projects[0].ProjectPath;
        public IReadOnlyList<string> WorkspaceFiles => [];
        public IReadOnlyList<string> OpenDocumentPaths => [];
        public IReadOnlyDictionary<string, string> OpenDocumentTexts() => new Dictionary<string, string>();
        public (string Path, int Line)? ActiveLocation => null;
        public string? SelectedExplorerFile => null;
        public IUserDialogService Dialogs => FakeDialogs;
        public CancellationToken Lifetime => CancellationToken.None;

        /// <summary>As the shell does: a failure is reported, not thrown.</summary>
        public async Task GuardAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                Errors.Add(exception.Message);
            }
        }

        public void ReportStatus(string status) => Statuses.Add(status);
        public Task NavigateAsync(string path, int line, int column) => Task.CompletedTask;

        public Task OpenDocumentAsync(string path)
        {
            Opened.Add(path);
            return Task.CompletedTask;
        }

        public Task<bool> CloseDocumentAsync(string path) => Task.FromResult(true);
    }
}
