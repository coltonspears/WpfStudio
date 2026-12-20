using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.App.Features.Testing;

/// <summary>
/// The run setup every run of the workspace's tests uses, whoever starts it: the pane, the editor's lenses, Run affected, coverage or an
/// agent. It is read when the pane is first seen or a run starts, not when the solution opens, and saved a moment after each change.
/// Also one case of a parameterized test, run or debugged on its own.
/// </summary>
public sealed partial class TestsViewModel : ITestRunSetupHost
{
    private TestRunSetupStore? _setupStore;
    private string? _setupWorkspace;
    private (string Workspace, Task Task)? _setupLoading;
    private CancellationTokenSource? _setupSave;

    /// <summary>The run setup form, shown over the list while <see cref="IsRunSetupOpen"/>.</summary>
    public TestRunSetupViewModel RunSetup => field ??= new(this);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlaylistPanelShown))]
    public partial bool IsRunSetupOpen { get; set; }

    partial void OnIsRunSetupOpenChanged(bool value)
    {
        if (value) OpenRunSetupAsync().Forget(fault => _host.ReportStatus(fault.Message));
    }

    /// <summary>True when the setup changes anything, which the toolbar shows with a dot on its button.</summary>
    [ObservableProperty]
    public partial bool HasRunSetup { get; private set; }

    /// <summary>What the setup changes, for the button's tooltip.</summary>
    [ObservableProperty]
    public partial string RunSetupSummary { get; private set; } = "Run setup: a settings file, environment variables, a configuration, a framework and arguments for every test run";

    /// <summary>True when the selected row is one case of a parameterized test.</summary>
    public bool IsCaseSelected => Selected is { Kind: TestNodeKind.Case };

    [RelayCommand]
    private void ToggleRunSetup() => IsRunSetupOpen = !IsRunSetupOpen;

    /// <summary>Opens the Tests pane with its run setup form.</summary>
    [RelayCommand]
    private void ShowRunSetup()
    {
        _messenger.Send(new ShowToolMessage(Workbenches.Tests));
        if (_host.WorkspacePath is null)
        {
            _host.ReportStatus("Open a solution to set up its test runs");
            return;
        }
        IsRunSetupOpen = true;
    }

    private async Task OpenRunSetupAsync()
    {
        await EnsureRunSetupAsync();
        await RunSetup.OpenedAsync();
    }

    private TestRunSetupStore SetupStore => _setupStore ??= CreateSetupStore(_host.DataDirectory);

    private static TestRunSetupStore CreateSetupStore(string directory)
    {
        var protector = new WindowsSecretProtector("WpfStudio.TestRunSetup.v1");
        return new(directory, protector.Protect, protector.Unprotect);
    }

    /// <summary>Reads the workspace's setup, unless it is read already. A file that cannot be read leaves the setup empty.</summary>
    internal async Task EnsureRunSetupAsync()
    {
        if (_host.WorkspacePath is not { } workspace || string.Equals(_setupWorkspace, workspace, StringComparison.OrdinalIgnoreCase)) return;
        if (_setupLoading is not { } loading || !string.Equals(loading.Workspace, workspace, StringComparison.OrdinalIgnoreCase))
            _setupLoading = loading = (workspace, LoadRunSetupAsync(workspace));
        await loading.Task;
    }

    private async Task LoadRunSetupAsync(string workspace)
    {
        (TestRunSetup Setup, IReadOnlyList<string> Unreadable) loaded;
        var store = SetupStore;
        // Windows data protection and the file are off the UI thread.
        try
        {
            loaded = await Task.Run(() => store.LoadAsync(workspace, _host.Lifetime), _host.Lifetime);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            loaded = (TestRunSetup.None, []);
        }
        if (!string.Equals(_host.WorkspacePath, workspace, StringComparison.OrdinalIgnoreCase)) return;
        _setupWorkspace = workspace;
        RunSetup.Load(loaded.Setup, loaded.Unreadable);
    }

    /// <summary>Another workspace: its own setup is read when it is needed.</summary>
    private void ForgetRunSetup()
    {
        _setupSave?.Cancel();
        _setupWorkspace = null;
        _setupLoading = null;
        IsRunSetupOpen = false;
        // Nothing is saved for a workspace while it is not the one read.
        RunSetup.Reset();
    }

    string? ITestRunSetupHost.WorkspacePath => _host.WorkspacePath;
    IReadOnlyList<string> ITestRunSetupHost.Configurations => _host.Configurations;
    string ITestRunSetupHost.ToolbarConfiguration => _host.Configuration;
    IReadOnlyList<string> ITestRunSetupHost.TestProjectPaths => [.. _all.Select(project => project.ProjectPath)];
    Task<string?> ITestRunSetupHost.PickRunSettingsAsync(string? folder) => _host.PickRunSettingsAsync(folder);
    void ITestRunSetupHost.Close() => IsRunSetupOpen = false;

    async Task<IReadOnlyList<TestRunSetupProject>> ITestRunSetupHost.InspectTestProjectsAsync(CancellationToken cancel)
    {
        var configuration = RunSetup.Applied.Configuration ?? _host.Configuration;
        var projects = new List<TestRunSetupProject>();
        foreach (var path in _all.Select(project => project.ProjectPath).ToArray())
        {
            var project = await Task.Run(() => _build.InspectTestProjectAsync(path, configuration, evaluate: true, cancel), cancel);
            projects.Add(project);
            Mark(project);
        }
        return projects;
    }

    void ITestRunSetupHost.RunSetupChanged(TestRunSetup setup)
    {
        HasRunSetup = setup.IsActive;
        RunSetupSummary = setup.IsActive ? "Run setup" + Environment.NewLine + setup.Describe() : "Run setup: tests run as the projects and the build toolbar say";
        if (_setupWorkspace is not { } workspace) return;
        _setupSave?.Cancel();
        var save = _setupSave = new CancellationTokenSource();
        var store = SetupStore;
        SaveAsync().Forget(fault => _host.ReportStatus("The test run setup could not be saved: " + fault.Message));

        // A moment after the last change, so that typing a value writes it once.
        async Task SaveAsync()
        {
            await Task.Delay(400, save.Token);
            await Task.Run(() => store.SaveAsync(workspace, setup, CancellationToken.None), CancellationToken.None);
        }
    }

    /// <summary>Finds out, from their files only, which test projects use Microsoft.Testing.Platform, and marks them in the list.</summary>
    private async Task MarkProjectsAsync(IReadOnlyList<string> paths)
    {
        var configuration = RunSetup.Applied.Configuration ?? _host.Configuration;
        // Asked again after each reading of the tests; the language service's builder keeps the answer until a project file changes.
        foreach (var path in paths)
        {
            var project = await Task.Run(() => _build.InspectTestProjectAsync(path, configuration, evaluate: false, _host.Lifetime), _host.Lifetime);
            Mark(project);
        }
    }

    private void Mark(TestRunSetupProject project)
    {
        if (_host.WorkspacePath is null) return;
        if (_all.Find(row => row.ProjectPath.Equals(project.Path, StringComparison.OrdinalIgnoreCase)) is { } row) row.PlatformNote = project.Note;
    }

    // ------------------------------------------------------------------ One case

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RunCaseAsync(TestNode? row) => RunRowAsync(row ?? Selected, debug: false);

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task DebugCaseAsync(TestNode? row) => RunRowAsync(row ?? Selected, debug: true);

    /// <summary>
    /// Runs one case of a parameterized test, by the name its framework gives it. When the name cannot pick it out alone, the status says
    /// why and the test runs with all its cases.
    /// </summary>
    private Task RunCaseRowAsync(TestNode row, bool debug)
    {
        var test = row.Parent!;
        var filter = row.Result is { } result ? TestFilter.ForCase(result, test.Results) : new(null, "This case has no result to name it by, so all cases of the test run");
        var key = new TestKey(test.ProjectPath, test.Test.ClassName, test.Test.Method, CaseFilter: filter.Filter);
        if (filter.Reason is { } reason) _host.ReportStatus(reason);
        return RunAsync(() => [key], debug, default);
    }
}
