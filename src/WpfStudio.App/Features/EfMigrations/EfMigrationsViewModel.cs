using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Workspace.EfMigrations;

namespace WpfStudio.App.Features.EfMigrations;

/// <summary>
/// Tools > EF Core migrations: the project, startup project, context and build as dropdowns, the migrations with their applied
/// mark, and Add, Remove last, Update database and Script, each run as <c>dotnet ef</c> with the switches those choices give.
/// Nothing runs until the window opens. The first command after it opens (or after Refresh, or after a migration was added or
/// removed) builds the startup project; the commands after it pass <c>--no-build</c>.
/// </summary>
public sealed partial class EfMigrationsViewModel(IEfMigrationsHost host) : ObservableObject
{
    /// <summary>Folders Add migration offers, at most; a project with more lists the first in name order.</summary>
    private const int ListedFolders = 300;

    private CancellationTokenSource? _operation;
    /// <summary>What the last successful build was for: the project, startup project, configuration and framework; null when the next command must build.</summary>
    private string? _builtFor;
    private string? _frameworksFor;
    private string? _workspacePath;
    private bool _updating;

    public ObservableCollection<WorkspaceProject> Projects { get; } = [];
    public ObservableCollection<WorkspaceProject> StartupProjects { get; } = [];
    public ObservableCollection<EfMigrationsContext> Contexts { get; } = [];
    public ObservableCollection<string> Configurations { get; } = [];
    public ObservableCollection<string> Frameworks { get; } = [];
    /// <summary>Newest first, with "(empty database)" last when there is any migration.</summary>
    public ObservableCollection<EfMigrationsRow> Migrations { get; } = [];
    public ObservableCollection<EfMigrationsFolderChoice> OutputFolders { get; } = [];
    public ObservableCollection<EfMigrationsToolVersion> InstallVersions { get; } = [];
    /// <summary>"(empty database)", then the migrations oldest first.</summary>
    public ObservableCollection<EfMigrationsRow> ScriptFromChoices { get; } = [];
    /// <summary>The migrations, oldest first.</summary>
    public ObservableCollection<EfMigrationsRow> ScriptToChoices { get; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstallNote))]
    public partial WorkspaceProject? SelectedProject { get; set; }

    [ObservableProperty]
    public partial WorkspaceProject? SelectedStartupProject { get; set; }

    [ObservableProperty]
    public partial EfMigrationsContext? SelectedContext { get; set; }

    [ObservableProperty]
    public partial string? Configuration { get; set; }

    [ObservableProperty]
    public partial string? TargetFramework { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateDatabaseCommand))]
    public partial EfMigrationsRow? SelectedMigration { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChoose))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(ShowAddCommand), nameof(AddCommand), nameof(RemoveLastCommand), nameof(UpdateDatabaseCommand), nameof(ShowScriptCommand),
        nameof(ScriptCommand), nameof(InstallToolCommand), nameof(RestoreToolsCommand), nameof(CancelCommand))]
    public partial bool IsRunning { get; private set; }

    /// <summary>What is running, shown beside Cancel.</summary>
    [ObservableProperty]
    public partial string RunningText { get; private set; } = "";

    /// <summary>The last failure in one sentence, ending with where the details are.</summary>
    [ObservableProperty]
    public partial string Error { get; private set; } = "";

    /// <summary>Something the list cannot show, such as the applied state when the database was out of reach.</summary>
    [ObservableProperty]
    public partial string Notice { get; private set; } = "";

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToolMissing), nameof(IsToolUnrestored), nameof(IsToolReady))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(ShowAddCommand), nameof(RemoveLastCommand), nameof(UpdateDatabaseCommand), nameof(ShowScriptCommand), nameof(InstallToolCommand), nameof(RestoreToolsCommand))]
    public partial EfMigrationsToolState ToolState { get; private set; }

    /// <summary>The tool's version and where it comes from, such as "dotnet-ef 9.0.1, local tool".</summary>
    [ObservableProperty]
    public partial string ToolText { get; private set; } = "";

    [ObservableProperty]
    public partial EfMigrationsToolVersion? InstallVersion { get; set; }

    [ObservableProperty]
    public partial bool IsAdding { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameProblem))]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial string NewMigrationName { get; set; } = "";

    [ObservableProperty]
    public partial EfMigrationsFolderChoice? OutputFolder { get; set; }

    /// <summary>Also revert the last migration in the database when removing it (<c>--force</c>).</summary>
    [ObservableProperty]
    public partial bool ForceRemove { get; set; }

    /// <summary>The migration file the last Add wrote, which Open shows in an editor.</summary>
    [ObservableProperty]
    public partial string? AddedMigrationFile { get; private set; }

    [ObservableProperty]
    public partial bool IsScripting { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScriptProblem))]
    [NotifyCanExecuteChangedFor(nameof(ScriptCommand))]
    public partial EfMigrationsRow? ScriptFrom { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScriptProblem))]
    [NotifyCanExecuteChangedFor(nameof(ScriptCommand))]
    public partial EfMigrationsRow? ScriptTo { get; set; }

    public bool CanChoose => !IsRunning;
    public bool IsToolMissing => ToolState == EfMigrationsToolState.Missing;
    public bool IsToolUnrestored => ToolState == EfMigrationsToolState.NeedsRestore;
    public bool IsToolReady => ToolState == EfMigrationsToolState.Ready;
    /// <summary>The context dropdown shows only when there is a choice to make.</summary>
    public bool ShowsContext => Contexts.Count > 1;
    public bool ShowsFramework => Frameworks.Count > 1;
    public bool HasMigrations => Migrations.Any(row => !row.IsEmptyDatabase);
    public bool HasProjects => Projects.Count > 0;
    public string ListCaption => !HasMigrations ? "" : Migrations.Count(row => !row.IsEmptyDatabase) is var count && count == 1 ? "1 migration, newest first" : $"{count} migrations, newest first";

    /// <summary>Why the name in the Add box cannot be used, in one sentence; empty while it is empty or can be used.</summary>
    public string NameProblem => NewMigrationName.Trim().Length == 0 ? "" : EfMigrationsNames.Check(NewMigrationName, MigrationNames());
    public string ScriptProblem => ScriptFrom is { } from && ScriptTo is { } to && from.Id == to.Id ? "Choose two different migrations: from one to itself is an empty script." : "";

    public string InstallNote => "Adds .config/dotnet-tools.json to the solution's folder if it has none, and installs dotnet-ef from NuGet into it. "
        + "Commit the manifest so everyone gets the same version with dotnet tool restore.";

    private IEnumerable<string> MigrationNames() => Migrations.Where(row => !row.IsEmptyDatabase).Select(row => row.Name);

    /// <summary>Opens the window on <paramref name="activeProjectPath"/> when it uses EF Core, checks the tool and lists the migrations.</summary>
    public async Task OpenAsync(string? activeProjectPath)
    {
        IsOpen = true;
        host.OverlayChanged(true);
        // Reopened while a command still runs: it keeps its state and reports when it is done.
        if (IsRunning) return;
        Error = "";
        Notice = "";
        Status = "";
        IsAdding = false;
        IsScripting = false;
        // The editors could change the code while the window was closed, so the first command builds again.
        _builtFor = null;
        _frameworksFor = null;
        if (!string.Equals(_workspacePath, host.WorkspacePath, StringComparison.OrdinalIgnoreCase)) ClearListed();
        _workspacePath = host.WorkspacePath;
        _updating = true;
        try
        {
            var previousProject = SelectedProject?.ProjectPath;
            var previousStartup = SelectedStartupProject?.ProjectPath;
            Reset(Projects, host.WorkspaceProjects.Where(EfMigrationsTool.ReferencesEfCore).OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase));
            var executables = host.WorkspaceProjects.Where(project => project.IsExecutable).OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            // A solution without a program can still use a class library as the startup project, with a design-time factory.
            Reset(StartupProjects, executables.Length > 0 ? executables : Projects.ToArray());
            var configuration = Configuration;
            Reset(Configurations, host.Configurations);
            Configuration = Configurations.FirstOrDefault(known => known == configuration) ?? Configurations.FirstOrDefault(known => known == host.Configuration) ?? Configurations.FirstOrDefault();
            SelectedProject = Find(Projects, activeProjectPath) ?? Find(Projects, previousProject) ?? Projects.FirstOrDefault();
            SelectedStartupProject = Find(StartupProjects, previousStartup) ?? Find(StartupProjects, host.StartupProject?.ProjectPath)
                ?? Find(StartupProjects, SelectedProject?.ProjectPath) ?? StartupProjects.FirstOrDefault();
        }
        finally
        {
            _updating = false;
        }
        OnPropertyChanged(nameof(HasProjects));
        ProjectChosen();
        if (SelectedProject is null)
        {
            ClearListed();
            Error = "No project of this solution references Entity Framework Core. Add a provider package, such as Microsoft.EntityFrameworkCore.SqlServer, to the project that holds the DbContext.";
            return;
        }
        await OperateAsync("Checking the dotnet ef tool…", async token =>
        {
            await DetectToolAsync(token);
            if (IsToolReady) await ListAsync(token);
        });
    }

    [RelayCommand]
    private void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        IsAdding = false;
        IsScripting = false;
        host.OverlayChanged(false);
    }

    /// <summary>Another solution opened or this one closed: what was listed belongs to the old one.</summary>
    public void WorkspaceChanged(string? workspacePath)
    {
        if (string.Equals(workspacePath, _workspacePath, StringComparison.OrdinalIgnoreCase)) return;
        _operation?.Cancel();
        Close();
        ClearListed();
        _updating = true;
        try
        {
            Projects.Clear();
            StartupProjects.Clear();
            SelectedProject = null;
            SelectedStartupProject = null;
        }
        finally
        {
            _updating = false;
        }
        _workspacePath = workspacePath;
        _builtFor = null;
        _frameworksFor = null;
        ToolState = EfMigrationsToolState.Unknown;
        ToolText = "";
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync() => OperateAsync("Building and listing the migrations…", async token =>
    {
        // Refresh is how the user says the code changed: build again.
        _builtFor = null;
        if (!IsToolReady) await DetectToolAsync(token);
        if (IsToolReady) await ListAsync(token);
    });

    private bool CanRefresh() => !IsRunning && SelectedProject is not null && SelectedStartupProject is not null;

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Cancel() => _operation?.Cancel();

    // ============================================================ Tool

    [RelayCommand(CanExecute = nameof(CanInstallTool))]
    private Task InstallToolAsync() => OperateAsync("Installing dotnet-ef…", async token =>
    {
        var folder = WorkingDirectory();
        if (await Task.Run(() => EfMigrationsTool.FindManifest(folder), token) is null
            && await StepAsync("Create a tool manifest", EfMigrationsCommandLine.NewToolManifest(), false, token) is not { Succeeded: true }) return;
        if (await StepAsync("Install dotnet-ef", EfMigrationsCommandLine.InstallTool(InstallVersion?.Version), false, token) is not { Succeeded: true }) return;
        await DetectToolAsync(token);
        if (IsToolReady)
        {
            Status = $"Installed {ToolText}.";
            await ListAsync(token);
        }
    });

    private bool CanInstallTool() => !IsRunning && IsToolMissing;

    [RelayCommand(CanExecute = nameof(CanRestoreTools))]
    private Task RestoreToolsAsync() => OperateAsync("Restoring the local tools…", async token =>
    {
        if (await StepAsync("Restore local tools", EfMigrationsCommandLine.RestoreTools(), false, token) is not { Succeeded: true }) return;
        await DetectToolAsync(token);
        if (IsToolReady) await ListAsync(token);
    });

    private bool CanRestoreTools() => !IsRunning && IsToolUnrestored;

    /// <summary>Runs <c>dotnet ef --version</c> where the solution is, which finds a local tool first, then a global one.</summary>
    private async Task DetectToolAsync(CancellationToken token)
    {
        var folder = WorkingDirectory();
        var manifest = await Task.Run(() => EfMigrationsTool.FindManifest(folder), token);
        var listed = manifest is null ? null : await Task.Run(() => EfMigrationsTool.LocalVersion(manifest), token);
        var run = await host.RunAsync(new("Check dotnet ef", folder, EfMigrationsCommandLine.ToolVersion(), Exclusive: false), token);
        if (run is null)
        {
            ToolState = EfMigrationsToolState.Unknown;
            Error = "The tool check did not start. Try again in a moment.";
            return;
        }
        token.ThrowIfCancellationRequested();
        if (run.Succeeded && EfMigrationsOutput.ReadToolVersion(run.Output) is { } version)
        {
            ToolState = EfMigrationsToolState.Ready;
            ToolText = $"dotnet-ef {version}, " + (listed is not null ? "local tool" : "global tool");
            ToolVersionNotice(version);
            return;
        }
        ToolText = "";
        ToolState = EfMigrationsOutput.NeedsToolRestore(run.Output) ? EfMigrationsToolState.NeedsRestore : EfMigrationsToolState.Missing;
        if (ToolState == EfMigrationsToolState.Missing && !EfMigrationsOutput.IsToolMissing(run.Output) && run.ExitCode != 0)
            Fail(run, "The dotnet ef tool did not start");
    }

    /// <summary>A tool older than the project's EF Core works, but the tool says to update it; say it here once, in plain words.</summary>
    private void ToolVersionNotice(string version)
    {
        if (SelectedProject is not { } project || EfMigrationsTool.EfCoreMajor(project) is not { } efCore || EfMigrationsOutput.MajorVersion(version) is not { } tool || tool >= efCore) return;
        Notice = $"dotnet-ef {version} is older than EF Core {efCore} in {project.Name}. Update the tool to version {efCore} for the newest features and fixes.";
    }

    // ============================================================ Listing

    /// <summary>Lists the contexts (building first unless already built), then the chosen context's migrations.</summary>
    private async Task ListAsync(CancellationToken token)
    {
        if (await TargetAsync(token) is not { } target) return;
        var run = await StepAsync("List contexts", EfMigrationsCommandLine.ListContexts(target), true, token);
        if (run is not { Succeeded: true })
        {
            if (run is not null) ClearListed();
            return;
        }
        if (EfMigrationsOutput.ReadContexts(run.Output) is not { } contexts)
        {
            Unreadable(run, "contexts");
            return;
        }
        _builtFor = BuildKey();
        var previous = SelectedContext?.SafeName;
        _updating = true;
        try
        {
            Reset(Contexts, contexts);
            SelectedContext = Contexts.FirstOrDefault(context => context.SafeName == previous) ?? Contexts.FirstOrDefault();
        }
        finally
        {
            _updating = false;
        }
        OnPropertyChanged(nameof(ShowsContext));
        if (Contexts.Count == 0)
        {
            ShowMigrations([]);
            Error = $"{SelectedProject?.Name} has no DbContext the tool can find: add a class that derives from DbContext, then refresh.";
            return;
        }
        await ListMigrationsAsync(token);
    }

    private async Task ListMigrationsAsync(CancellationToken token)
    {
        if (await TargetAsync(token) is not { } target) return;
        var run = await StepAsync("List migrations", EfMigrationsCommandLine.ListMigrations(target), true, token);
        if (run is not { Succeeded: true }) return;
        if (EfMigrationsOutput.ReadMigrations(run.Output) is not { } migrations)
        {
            Unreadable(run, "migrations");
            return;
        }
        _builtFor = BuildKey();
        ShowMigrations(migrations);
        if (migrations.Any(migration => migration.Applied is null))
            Notice = EfMigrationsOutput.ConnectionProblem(run.Output) is { } reason
                ? "The database could not be reached, so the list does not show which migrations are applied: " + reason
                : "This version of dotnet-ef does not say which migrations are applied.";
        else if (Notice.StartsWith("The database could not be reached", StringComparison.Ordinal) || Notice.StartsWith("This version of dotnet-ef", StringComparison.Ordinal)) Notice = "";
    }

    private void ShowMigrations(IReadOnlyList<EfMigrationsMigration> migrations)
    {
        var selected = SelectedMigration?.Id;
        var rows = migrations.Select(migration => new EfMigrationsRow(migration.Id, migration.Name, migration.Applied)).ToArray();
        _updating = true;
        try
        {
            Reset(Migrations, rows.Reverse().Concat(rows.Length > 0 ? [EfMigrationsRow.EmptyDatabase] : []));
            SelectedMigration = Migrations.FirstOrDefault(row => row.Id == selected);
            Reset(ScriptToChoices, rows);
            Reset(ScriptFromChoices, rows.Length > 0 ? [EfMigrationsRow.EmptyDatabase, .. rows] : []);
        }
        finally
        {
            _updating = false;
        }
        if (rows.Length == 0) IsScripting = false;
        OnPropertyChanged(nameof(HasMigrations));
        OnPropertyChanged(nameof(ListCaption));
        OnPropertyChanged(nameof(NameProblem));
        NotifyCommands();
    }

    private void ClearListed()
    {
        _updating = true;
        try
        {
            Contexts.Clear();
            SelectedContext = null;
        }
        finally
        {
            _updating = false;
        }
        OnPropertyChanged(nameof(ShowsContext));
        ShowMigrations([]);
        AddedMigrationFile = null;
    }

    // ============================================================ Add

    [RelayCommand(CanExecute = nameof(CanShowAdd))]
    private void ShowAdd()
    {
        IsScripting = false;
        NewMigrationName = "";
        OutputFolder = OutputFolders.FirstOrDefault();
        IsAdding = true;
    }

    private bool CanShowAdd() => !IsRunning && IsToolReady && Contexts.Count > 0;

    [RelayCommand]
    private void CancelAdd() => IsAdding = false;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private Task AddAsync()
    {
        var name = NewMigrationName.Trim();
        var folder = OutputFolder?.Path;
        return OperateAsync($"Adding the migration {name}…", async token =>
        {
            if (await TargetAsync(token) is not { } target) return;
            var run = await StepAsync("Add migration", EfMigrationsCommandLine.AddMigration(target, name, folder), true, token);
            if (run is not { Succeeded: true }) return;
            // The new files are not compiled yet: the list that follows builds them.
            _builtFor = null;
            IsAdding = false;
            AddedMigrationFile = await Task.Run(() => AddedFile(EfMigrationsOutput.ReadAddedFiles(run.Output)?.MigrationFile, name), token);
            Status = $"Added the migration {name}. Update the database to apply it.";
            await ListMigrationsAsync(token);
        });
    }

    private bool CanAdd() => !IsRunning && NewMigrationName.Trim().Length > 0 && NameProblem.Length == 0;

    /// <summary>The file the tool reported, or, when it reported none that exists, the newest <c>*_Name.cs</c> in the project.</summary>
    private string? AddedFile(string? reported, string name)
    {
        if (reported is not null && File.Exists(reported)) return reported;
        if (SelectedProject?.ProjectPath is not { } projectPath || Path.GetDirectoryName(projectPath) is not { } folder) return null;
        try
        {
            return Directory.EnumerateFiles(folder, "*_" + name + ".cs", SearchOption.AllDirectories)
                .Where(path => !IsBuildFolder(Path.GetRelativePath(folder, path))).OrderByDescending(Path.GetFileName, StringComparer.Ordinal).FirstOrDefault();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [RelayCommand]
    private async Task OpenAddedMigrationAsync()
    {
        if (AddedMigrationFile is not { } path) return;
        Close();
        await host.OpenFileAsync(path);
    }

    // ============================================================ Remove last

    [RelayCommand(CanExecute = nameof(CanRemoveLast))]
    private async Task RemoveLastAsync()
    {
        if (Migrations.FirstOrDefault(row => !row.IsEmptyDatabase) is not { } last) return;
        var context = SelectedContext;
        var force = ForceRemove;
        var message = force
            ? $"Remove {last.Name}? Its files are deleted, the model snapshot goes back to the migration before it, and if the database has it applied, its Down method runs there first."
            : $"Remove {last.Name}? Its files are deleted and the model snapshot goes back to the migration before it. The tool refuses if the database has it applied.";
        if (!await host.ConfirmAsync("Remove the last migration", message)) return;
        await OperateAsync($"Removing the migration {last.Name}…", async token =>
        {
            // What was confirmed: that migration, of that context. Anything else is not removed.
            if (!ReferenceEquals(SelectedContext, context) || !ReferenceEquals(Migrations.FirstOrDefault(row => !row.IsEmptyDatabase), last))
            {
                ListChanged();
                return;
            }
            if (await TargetAsync(token) is not { } target) return;
            var run = await StepAsync("Remove last migration", EfMigrationsCommandLine.RemoveMigration(target, force), true, token);
            if (run is not { Succeeded: true }) return;
            // The removed migration is still in the last build: the list that follows builds again.
            _builtFor = null;
            ForceRemove = false;
            if (AddedMigrationFile is { } added && !File.Exists(added)) AddedMigrationFile = null;
            Status = $"Removed the migration {last.Name}.";
            await ListMigrationsAsync(token);
        });
    }

    private void ListChanged() => Error = "The context or its list changed before the command ran, so nothing was changed. Check the list and try again.";

    private bool CanRemoveLast() => !IsRunning && IsToolReady && HasMigrations;

    // ============================================================ Update database

    [RelayCommand(CanExecute = nameof(CanUpdateDatabase))]
    private async Task UpdateDatabaseAsync()
    {
        if (SelectedMigration is not { } chosen) return;
        var context = SelectedContext;
        // Rows are newest first: the applied rows above the chosen one are the migrations an update to it reverts.
        var index = Migrations.IndexOf(chosen);
        var reverted = Migrations.Take(index).Where(row => row.Applied != false).ToArray();
        if (reverted.Length > 0)
        {
            var which = reverted.All(row => row.IsApplied) ? $"{Count(reverted.Length)} applied after it" : $"any of the {Count(reverted.Length)} after it that are applied";
            if (!await host.ConfirmAsync("Revert the database",
                $"Update the database to {chosen.Name}? The Down methods of {which} run, which can drop tables, columns and their data.")) return;
        }
        await OperateAsync(chosen.IsEmptyDatabase ? "Reverting every migration in the database…" : $"Updating the database to {chosen.Name}…", async token =>
        {
            if (!ReferenceEquals(SelectedContext, context) || !Migrations.Contains(chosen))
            {
                ListChanged();
                return;
            }
            if (await TargetAsync(token) is not { } target) return;
            var run = await StepAsync("Update database", EfMigrationsCommandLine.UpdateDatabase(target, chosen.Id), true, token);
            if (run is not { Succeeded: true }) return;
            Status = chosen.IsEmptyDatabase ? "The database has no migration applied now." : $"The database is at {chosen.Name} now.";
            await ListMigrationsAsync(token);
        });

        static string Count(int count) => count == 1 ? "the migration" : $"the {count} migrations";
    }

    private bool CanUpdateDatabase() => !IsRunning && IsToolReady && SelectedMigration is not null;

    // ============================================================ Script

    [RelayCommand(CanExecute = nameof(CanShowScript))]
    private void ShowScript()
    {
        IsAdding = false;
        ScriptFrom = ScriptFromChoices.FirstOrDefault();
        ScriptTo = ScriptToChoices.LastOrDefault();
        IsScripting = true;
    }

    private bool CanShowScript() => !IsRunning && IsToolReady && HasMigrations;

    [RelayCommand]
    private void CancelScript() => IsScripting = false;

    [RelayCommand(CanExecute = nameof(CanScript))]
    private async Task ScriptAsync()
    {
        if (ScriptFrom is not { } from || ScriptTo is not { } to || SelectedProject is not { } project) return;
        var suggested = Path.Combine(Path.GetDirectoryName(project.ProjectPath) ?? WorkingDirectory(), $"{(from.IsEmptyDatabase ? "Start" : from.Name)}-to-{to.Name}.sql");
        if (await host.PickScriptPathAsync(suggested) is not { Length: > 0 } path) return;
        var written = false;
        await OperateAsync("Writing the SQL script…", async token =>
        {
            if (await TargetAsync(token) is not { } target) return;
            var run = await StepAsync("Script migrations", EfMigrationsCommandLine.Script(target, from.Id, to.Id, path), true, token);
            if (run is not { Succeeded: true }) return;
            IsScripting = false;
            Status = "Wrote " + path;
            written = true;
        });
        // The script opens in an editor tab, in front of which this window would stay.
        if (!written) return;
        Close();
        await host.OpenFileAsync(path);
    }

    private bool CanScript() => !IsRunning && ScriptFrom is not null && ScriptTo is not null && ScriptProblem.Length == 0;

    // ============================================================ Choices

    partial void OnSelectedProjectChanged(WorkspaceProject? value)
    {
        if (_updating) return;
        ProjectChosen();
        Relist();
    }

    partial void OnSelectedStartupProjectChanged(WorkspaceProject? value)
    {
        if (!_updating) Relist();
    }

    partial void OnConfigurationChanged(string? value)
    {
        if (!_updating) Relist();
    }

    partial void OnTargetFrameworkChanged(string? value)
    {
        if (!_updating) Relist();
    }

    partial void OnSelectedContextChanged(EfMigrationsContext? value)
    {
        if (_updating) return;
        // The rows, the selected one and the script range are the old context's. They go before the new list is asked for, so
        // that if it fails, is cancelled or cannot start, Remove last and Update cannot act on them against the new context.
        ScriptFrom = null;
        ScriptTo = null;
        ShowMigrations([]);
        if (value is null || !IsToolReady) return;
        OperateAsync("Listing the migrations…", ListMigrationsAsync).Forget(ShowFault);
    }

    partial void OnIsAddingChanged(bool value)
    {
        if (value) NotifyCommands();
    }

    /// <summary>A choice that changes what is built: what was listed is for the old one, so list again, building first.</summary>
    private void Relist()
    {
        _builtFor = null;
        ClearListed();
        Error = "";
        Status = "";
        if (!IsOpen || IsRunning || SelectedProject is null || SelectedStartupProject is null) return;
        OperateAsync("Building and listing the migrations…", async token =>
        {
            if (!IsToolReady) await DetectToolAsync(token);
            if (IsToolReady) await ListAsync(token);
        }).Forget(ShowFault);
    }

    /// <summary>What depends on the chosen project alone: the folders Add can use and the tool version Install offers.</summary>
    private void ProjectChosen()
    {
        var project = SelectedProject;
        Reset(OutputFolders, [new EfMigrationsFolderChoice(null, "Beside the other migrations (Migrations for the first)"), .. Folders(project).Select(folder => new EfMigrationsFolderChoice(folder, folder))]);
        OutputFolder = OutputFolders[0];
        Reset(InstallVersions, EfMigrationsTool.InstallChoices(project is null ? null : EfMigrationsTool.EfCoreMajor(project), project?.Name));
        InstallVersion = InstallVersions.FirstOrDefault();
    }

    /// <summary>The project's folders that hold its files, relative to it, without bin, obj and hidden folders.</summary>
    private static IEnumerable<string> Folders(WorkspaceProject? project)
    {
        if (project is null || Path.GetDirectoryName(project.ProjectPath) is not { } root) return [];
        return project.Files.Select(file => Path.GetDirectoryName(file.Path))
            .OfType<string>()
            .Select(folder => Path.GetRelativePath(root, folder))
            .Where(relative => relative != "." && !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative) && !IsBuildFolder(relative))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Take(ListedFolders);
    }

    private static bool IsBuildFolder(string relative)
    {
        var first = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], 2)[0];
        return first.Equals("bin", StringComparison.OrdinalIgnoreCase) || first.Equals("obj", StringComparison.OrdinalIgnoreCase) || first.StartsWith('.');
    }

    // ============================================================ Running

    /// <summary>
    /// Runs one user action (it can be several commands) with the buttons off and Cancel on. A failed step has already said
    /// why in <see cref="Error"/>; a cancelled one says so in <see cref="Status"/>.
    /// </summary>
    private async Task OperateAsync(string text, Func<CancellationToken, Task> work)
    {
        if (IsRunning) return;
        using var cancel = new CancellationTokenSource();
        _operation = cancel;
        IsRunning = true;
        RunningText = text;
        Error = "";
        try
        {
            await work(cancel.Token);
        }
        // Cancel here, or the shell's own Cancel, which ends the operation that holds its gate.
        catch (OperationCanceledException)
        {
            Status = "Cancelled.";
        }
        // dotnet missing from PATH, a folder that cannot be read: said here rather than lost in a command.
        catch (Exception exception)
        {
            Error = exception.Message;
        }
        finally
        {
            _operation = null;
            IsRunning = false;
            RunningText = "";
            NotifyCommands();
        }
    }

    /// <summary>One command of an action. Null when it did not start or failed, after saying why; cancelling throws.</summary>
    private async Task<EfMigrationsRun?> StepAsync(string label, IReadOnlyList<string> arguments, bool exclusive, CancellationToken token)
    {
        var run = await host.RunAsync(new EfMigrationsCommand(label, WorkingDirectory(), arguments, exclusive), token);
        if (run is null)
        {
            Error = "A build or another operation is running, or a document was not saved: try again when it has finished.";
            return null;
        }
        if (run.Cancelled) throw new OperationCanceledException(token);
        if (!run.Succeeded) Fail(run, null);
        return run;
    }

    private void Fail(EfMigrationsRun run, string? lead)
    {
        var sentence = EfMigrationsOutput.Explain(run.Output, run.ExitCode);
        Error = (lead is null ? sentence : $"{lead}: {char.ToLowerInvariant(sentence[0])}{sentence[1..]}") + " Details in Output.";
        if (EfMigrationsOutput.IsToolMissing(run.Output)) ToolState = EfMigrationsToolState.Missing;
        else if (EfMigrationsOutput.NeedsToolRestore(run.Output)) ToolState = EfMigrationsToolState.NeedsRestore;
        host.ShowOutput();
    }

    private void Unreadable(EfMigrationsRun run, string what)
    {
        Error = $"The tool finished without listing the {what}. Details in Output.";
        if (run.Output.Length > 0) host.ShowOutput();
    }

    private void ShowFault(Exception fault) => Error = fault.Message;

    /// <summary>The choices as the tool's switches; null (after saying why) when a choice is missing. Loads the startup project's frameworks first.</summary>
    private async Task<EfMigrationsTarget?> TargetAsync(CancellationToken token)
    {
        if (SelectedProject is not { } project || SelectedStartupProject is not { } startup)
        {
            Error = "Choose a project and a startup project.";
            return null;
        }
        if (!string.Equals(_frameworksFor, startup.ProjectPath, StringComparison.OrdinalIgnoreCase))
        {
            var frameworks = await host.TargetFrameworksAsync(startup, token);
            var previous = TargetFramework;
            _updating = true;
            try
            {
                Reset(Frameworks, frameworks);
                TargetFramework = Frameworks.FirstOrDefault(framework => framework == previous) ?? Frameworks.FirstOrDefault();
            }
            finally
            {
                _updating = false;
            }
            _frameworksFor = startup.ProjectPath;
            OnPropertyChanged(nameof(ShowsFramework));
        }
        return new EfMigrationsTarget(project.ProjectPath, startup.ProjectPath, Contexts.Count > 1 ? SelectedContext?.SafeName : null, Configuration,
            Frameworks.Count > 1 ? TargetFramework : null, NoBuild: _builtFor is not null && _builtFor == BuildKey());
    }

    private string BuildKey() => string.Join("|", SelectedProject?.ProjectPath, SelectedStartupProject?.ProjectPath, Configuration, TargetFramework);

    /// <summary>Where the commands run: the solution's folder, so the tool manifest beside it (or above it) is found.</summary>
    private string WorkingDirectory()
    {
        var path = host.WorkspacePath ?? SelectedProject?.ProjectPath ?? Environment.CurrentDirectory;
        return Directory.Exists(path) ? path : Path.GetDirectoryName(Path.GetFullPath(path)) ?? Environment.CurrentDirectory;
    }

    private void NotifyCommands()
    {
        RefreshCommand.NotifyCanExecuteChanged();
        ShowAddCommand.NotifyCanExecuteChanged();
        AddCommand.NotifyCanExecuteChanged();
        RemoveLastCommand.NotifyCanExecuteChanged();
        UpdateDatabaseCommand.NotifyCanExecuteChanged();
        ShowScriptCommand.NotifyCanExecuteChanged();
        ScriptCommand.NotifyCanExecuteChanged();
    }

    private static WorkspaceProject? Find(IEnumerable<WorkspaceProject> projects, string? path) =>
        path is null ? null : projects.FirstOrDefault(project => string.Equals(project.ProjectPath, path, StringComparison.OrdinalIgnoreCase));

    private static void Reset<T>(ObservableCollection<T> collection, IEnumerable<T> items)
    {
        collection.Clear();
        foreach (var item in items) collection.Add(item);
    }
}
