using WpfStudio.App.Features.ProjectProperties;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects;

namespace WpfStudio.Shell.Tests;

/// <summary>The project properties overlay against a fake host and a project on disk, without a shell.</summary>
public sealed partial class ProjectPropertiesViewModelTests : IDisposable
{
    private const string ProjectText = "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <PropertyGroup>\r\n    <OutputType>WinExe</OutputType>\r\n    <TargetFramework>net8.0-windows</TargetFramework>\r\n    <Nullable>enable</Nullable>\r\n    <UseWPF>true</UseWPF>\r\n  </PropertyGroup>\r\n  <PropertyGroup Condition=\"'$(Configuration)' == 'Release'\">\r\n    <DebugType>none</DebugType>\r\n  </PropertyGroup>\r\n</Project>\r\n";

    private readonly string _folder = Directory.CreateTempSubdirectory("wpfstudio-properties-").FullName;
    private readonly string _projectPath;
    private readonly Host _host;
    private readonly ProjectPropertiesViewModel _properties;

    public ProjectPropertiesViewModelTests()
    {
        _projectPath = Path.Combine(_folder, "Shop.csproj");
        File.WriteAllText(_projectPath, ProjectText);
        _host = new Host([new("shop", "Shop", _projectPath, "net8.0-windows", null, true, [])]);
        _properties = new(_host, new FakeDialogs(), new FakeDesktop(),
            _ => Task.FromResult<(IReadOnlyList<string>, IReadOnlyList<string>)>((["9.0.100"], ["4.8"])));
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private ProjectPropertyRow Row(string name) => _properties.PageRows.Concat(RowsOf(ProjectPropertyCatalog.BuildPage)).First(row => row.Name == name);

    private IEnumerable<ProjectPropertyRow> RowsOf(string page)
    {
        var shown = _properties.SelectedPage;
        _properties.SelectedPage = page;
        var rows = _properties.PageRows.ToArray();
        _properties.SelectedPage = shown;
        return rows;
    }

    [Fact]
    public async Task OpeningShowsDeclaredValuesWithChoicesFromTheInstalledSdks()
    {
        await _properties.OpenAsync(_projectPath);

        Assert.True(_properties.IsOpen);
        Assert.True(_properties.IsLoaded);
        Assert.Equal("SDK-style project", _properties.ProjectKind);
        var frameworks = Row(ProjectPropertyCatalog.FrameworksRow);
        Assert.Equal("net8.0-windows", frameworks.Value);
        Assert.Equal("net9.0-windows", frameworks.Suggestions[0]);
        Assert.Contains(frameworks.FrameworkOptions, option => option is { Name: "net8.0-windows", IsChecked: true });
        Assert.Contains("net48", frameworks.Suggestions);
        Assert.True(Row("UseWPF").IsOn);
        Assert.Equal("13.0", Row("LangVersion").Choices[^1].Value);
        var debugType = Row("DebugType");
        Assert.True(debugType.IsReadOnly);
        Assert.Contains("edit the project file", debugType.Note);
        Assert.False(_properties.HasChanges);
    }

    [Fact]
    public async Task ApplyShowsBothFilesForReviewThenWritesThemAndReloads()
    {
        await _properties.OpenAsync(_projectPath);
        Row("Nullable").Value = "disable";
        Row(ProjectPropertyCatalog.FrameworksRow).FrameworkOptions.First(option => option.Name == "net48").IsChecked = true;
        _properties.SelectedPage = ProjectPropertyCatalog.DebugPage;
        _properties.AddProfileCommand.Execute(null);
        _properties.SelectedProfile!.CommandLineArgs = "--demo";
        Assert.True(_properties.HasChanges);
        Assert.True(_properties.ApplyCommand.CanExecute(null));

        await _properties.ApplyCommand.ExecuteAsync(null);

        // One review shows both files: the project file and the new launchSettings.json.
        var reviewed = Assert.Single(_host.Reviewed);
        Assert.Equal([_projectPath, Path.Combine(_folder, "Properties", "launchSettings.json")], reviewed.Select(change => change.Path));
        var project = File.ReadAllText(_projectPath);
        Assert.Contains("<Nullable>disable</Nullable>\r\n", project);
        Assert.Contains("<TargetFrameworks>net8.0-windows;net48</TargetFrameworks>", project);
        Assert.DoesNotContain("<TargetFramework>", project);
        Assert.Contains("<DebugType>none</DebugType>", project);
        var launch = LaunchSettingsDocument.Parse(File.ReadAllText(Path.Combine(_folder, "Properties", "launchSettings.json"))).ReadProfiles();
        Assert.Equal("--demo", Assert.Single(launch).CommandLineArgs);
        Assert.Equal((_projectPath, true), _host.Written!.Value);
        // The page shows what is on disk now.
        Assert.False(_properties.HasChanges);
        Assert.Single(_properties.Profiles);
    }

    [Fact]
    public async Task ADeclinedReviewWritesNothing()
    {
        _host.Accept = false;
        await _properties.OpenAsync(_projectPath);
        Row("Nullable").Value = "warnings";

        await _properties.ApplyCommand.ExecuteAsync(null);

        Assert.Single(_host.Reviewed);
        Assert.Equal(ProjectText, File.ReadAllText(_projectPath));
        Assert.True(_properties.HasChanges);
    }

    [Fact]
    public async Task InvalidValuesAndUnsavedEditorEditsStopApply()
    {
        await _properties.OpenAsync(_projectPath);
        var name = Row("RootNamespace");

        name.Value = "Shop..Core";
        Assert.True(name.HasError);
        Assert.False(_properties.ApplyCommand.CanExecute(null));

        name.Value = "Shop.Core";
        Assert.True(_properties.ApplyCommand.CanExecute(null));
        _host.Unsaved.Add(_projectPath);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _properties.ApplyCommand.ExecuteAsync(null));
        Assert.Empty(_host.Reviewed);
        Assert.Equal(ProjectText, File.ReadAllText(_projectPath));
    }

    [Fact]
    public async Task TurningAToggleBackToItsDefaultRemovesTheDeclaration()
    {
        await _properties.OpenAsync(_projectPath);
        _properties.SelectedPage = ProjectPropertyCatalog.ApplicationPage;
        var wpf = _properties.PageRows.First(row => row.Name == "UseWPF");

        wpf.IsOn = false;

        Assert.Equal("", wpf.Value);
        await _properties.ApplyCommand.ExecuteAsync(null);
        Assert.DoesNotContain("UseWPF", File.ReadAllText(_projectPath));
    }

    [Fact]
    public async Task TurningOffAToggleThatDirectoryBuildPropsTurnsOnWritesFalse()
    {
        File.WriteAllText(Path.Combine(_folder, "Directory.Build.props"), "<Project>\r\n  <PropertyGroup>\r\n    <UseWPF>true</UseWPF>\r\n  </PropertyGroup>\r\n</Project>\r\n");
        await _properties.OpenAsync(_projectPath);
        _properties.SelectedPage = ProjectPropertyCatalog.ApplicationPage;
        var wpf = _properties.PageRows.First(row => row.Name == "UseWPF");

        wpf.IsOn = false;

        // Removing the project's true would leave the inherited true in force.
        Assert.Equal("false", wpf.Value);
        await _properties.ApplyCommand.ExecuteAsync(null);
        Assert.Contains("<UseWPF>false</UseWPF>", File.ReadAllText(_projectPath));
    }

    private string LaunchPath => Path.Combine(_folder, "Properties", "launchSettings.json");

    [Fact]
    public async Task WhenTheLaunchFileFailsTheProjectFileIsPutBackAndThePageKeepsEverything()
    {
        await _properties.OpenAsync(_projectPath);
        Row("Nullable").Value = "disable";
        _properties.SelectedPage = ProjectPropertyCatalog.DebugPage;
        _properties.AddProfileCommand.Execute(null);
        _properties.SelectedProfile!.CommandLineArgs = "--demo";
        // Someone else writes the launch file after the page read it, so its write is refused.
        _host.WhileReviewing = () =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LaunchPath)!);
            File.WriteAllText(LaunchPath, "{ \"profiles\": {} }");
        };

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => _properties.ApplyCommand.ExecuteAsync(null));

        Assert.Contains("put back", failure.Message);
        Assert.Equal(ProjectText, File.ReadAllText(_projectPath));
        Assert.Null(_host.Written);
        Assert.True(_properties.HasChanges);
        Assert.Equal("disable", Row("Nullable").Value);
        Assert.Equal("--demo", Assert.Single(_properties.Profiles).CommandLineArgs);
    }

    [Fact]
    public async Task ChangingOneProfileLeavesTheOthersAsWritten()
    {
        const string Launch = "{\r\n  \"profiles\": {\r\n    \"App\": {\r\n      \"commandName\": \"Project\"\r\n    },\r\n    \"Web \": {\r\n      \"commandName\": \"Project\",\r\n      \"environmentVariables\": {\r\n        \"LEVEL\": 3,\r\n        \"COMPLEX\": { \"a\": 1 }\r\n      }\r\n    }\r\n  }\r\n}\r\n";
        Directory.CreateDirectory(Path.GetDirectoryName(LaunchPath)!);
        File.WriteAllText(LaunchPath, Launch);
        await _properties.OpenAsync(_projectPath);
        _properties.SelectedPage = ProjectPropertyCatalog.DebugPage;

        _properties.Profiles.First(profile => profile.Name == "App").CommandLineArgs = "--demo";
        await _properties.ApplyCommand.ExecuteAsync(null);

        var written = File.ReadAllText(LaunchPath);
        Assert.Contains("\"commandLineArgs\": \"--demo\"", written);
        Assert.EndsWith(Launch[Launch.IndexOf("    \"Web \": {", StringComparison.Ordinal)..], written);
    }

    [Fact]
    public async Task AFileEditedInItsTabDuringTheReviewIsNotWritten()
    {
        await _properties.OpenAsync(_projectPath);
        Row("Nullable").Value = "disable";
        _host.WhileReviewing = () => _host.Unsaved.Add(_projectPath);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _properties.ApplyCommand.ExecuteAsync(null));

        Assert.Single(_host.Reviewed);
        Assert.Equal(ProjectText, File.ReadAllText(_projectPath));
        Assert.True(_properties.HasChanges);
    }

    private sealed class Host(IReadOnlyList<WorkspaceProject> projects) : IProjectPropertiesHost
    {
        public bool Accept { get; set; } = true;
        public Action? WhileReviewing { get; set; }
        public List<IReadOnlyList<FileChange>> Reviewed { get; } = [];
        public HashSet<string> Unsaved { get; } = new(StringComparer.OrdinalIgnoreCase);
        public (string Project, bool LaunchChanged)? Written { get; private set; }
        public IReadOnlyList<WorkspaceProject> WorkspaceProjects => projects;
        public string ActiveConfiguration => "Debug";

        public Task<bool> ReviewProjectChangesAsync(string title, IReadOnlyList<FileChange> changes, string warnings)
        {
            Reviewed.Add(changes);
            WhileReviewing?.Invoke();
            return Task.FromResult(Accept);
        }

        public bool HasUnsavedEdits(string path) => Unsaved.Contains(path);

        public Task ProjectFilesWrittenAsync(string projectPath, IReadOnlyList<string> paths, bool launchProfilesChanged)
        {
            Written = (projectPath, launchProfilesChanged);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<string>> FindStartupObjectsAsync(string projectPath, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>(["Shop.App"]);
        public Task RunDotNetInTerminalAsync(string title, string workingDirectory, IReadOnlyList<string> arguments) => Task.CompletedTask;
        public Task EditProjectFileAsync(string projectPath) => Task.CompletedTask;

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
        public IUserDialogService Dialogs { get; } = new FakeDialogs();
        public CancellationToken Lifetime => CancellationToken.None;
        public Task GuardAsync(Func<Task> action) => action();
        public void ReportStatus(string status) { }
        public Task NavigateAsync(string path, int line, int column) => Task.CompletedTask;
        public Task OpenDocumentAsync(string path) => Task.CompletedTask;
        public Task<bool> CloseDocumentAsync(string path) => Task.FromResult(true);
    }
}
