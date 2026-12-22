using WpfStudio.App.Features.Publish;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects.Publish;

namespace WpfStudio.Shell.Tests;

/// <summary>The Publish dialog against a fake host that stands in for the shell and for dotnet publish: nothing is ever really published.</summary>
public sealed class PublishViewModelTests : IDisposable
{
    private const string ProjectText = "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <PropertyGroup>\r\n    <OutputType>WinExe</OutputType>\r\n    <TargetFramework>net8.0-windows</TargetFramework>\r\n" +
        "    <UseWPF>true</UseWPF>\r\n    <AssemblyName>ShopApp</AssemblyName>\r\n  </PropertyGroup>\r\n</Project>\r\n";

    private const string FolderProfile =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<!--\r\nhttps://go.microsoft.com/fwlink/?LinkID=208121.\r\n-->\r\n<Project>\r\n  <PropertyGroup>\r\n" +
        "    <Configuration>Release</Configuration>\r\n    <Platform>Any CPU</Platform>\r\n    <PublishDir>bin\\Release\\net8.0-windows\\publish\\win-x64\\</PublishDir>\r\n" +
        "    <PublishProtocol>FileSystem</PublishProtocol>\r\n    <_TargetId>Folder</_TargetId>\r\n    <TargetFramework>net8.0-windows</TargetFramework>\r\n" +
        "    <RuntimeIdentifier>win-x64</RuntimeIdentifier>\r\n    <SelfContained>false</SelfContained>\r\n    <!-- Signed by the release pipeline. -->\r\n" +
        "    <SignOutput>true</SignOutput>\r\n    <PublishSingleFile>false</PublishSingleFile>\r\n    <PublishReadyToRun>false</PublishReadyToRun>\r\n  </PropertyGroup>\r\n</Project>";

    // A folder name with a space, as under "My Documents".
    private readonly string _folder = Path.Combine(Directory.CreateTempSubdirectory("wpfstudio-publish-").FullName, "Shop App");
    private readonly string _projectPath;
    private readonly Host _host;
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDesktop _desktop = new();
    private readonly PublishViewModel _publish;

    public PublishViewModelTests()
    {
        Directory.CreateDirectory(_folder);
        _projectPath = Path.Combine(_folder, "Shop.csproj");
        File.WriteAllText(_projectPath, ProjectText);
        _host = new Host([new("shop", "Shop", _projectPath, "net8.0-windows", null, true, []), new("lib", "Shop.Core", Path.Combine(_folder, "Core.csproj"), "net8.0", null, false, [])]);
        _publish = new(_host, _dialogs, _dialogs, _desktop, _desktop);
    }

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_folder)!, true);

    private string WriteProfile(string name, string text)
    {
        var path = PublishProfiles.PathOf(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public async Task OpeningListsOnlyProgramsAndStartsFromTheProjectsOwnSettings()
    {
        await _publish.OpenAsync(null);

        Assert.True(_publish.IsOpen);
        Assert.Equal(["Shop"], _publish.Projects.Select(project => project.Name));
        Assert.Equal("Release", _publish.Configuration);
        Assert.Equal("net8.0-windows", _publish.TargetFramework);
        Assert.Equal(PublishViewModel.FrameworkDependent, _publish.Deployment);
        Assert.Equal("", _publish.Runtime!.Id);
        Assert.Null(_publish.SelectedProfile!.File);
        Assert.True(_publish.PublishCommand.CanExecute(null));
    }

    [Fact]
    public async Task ChoosingSingleFilePicksARuntimeAndSaysSo()
    {
        await _publish.OpenAsync(_projectPath);

        _publish.SingleFile = true;

        Assert.Equal("win-x64", _publish.Runtime!.Id);
        Assert.Contains("win-x64", _publish.Notice);
        Assert.DoesNotContain(_publish.Runtimes, runtime => runtime.Id.Length == 0);
        Assert.Contains("-r win-x64", _publish.CommandLine);
        Assert.Contains("-p:PublishSingleFile=true", _publish.CommandLine);
        // The folder still follows the runtime: it was the default.
        Assert.Equal(PublishSettings.DefaultOutputFolder("Release", "net8.0-windows", "win-x64"), _publish.OutputFolder);
    }

    [Fact]
    public async Task AWpfProjectCannotBeTrimmed()
    {
        await _publish.OpenAsync(_projectPath);
        _publish.Deployment = PublishViewModel.SelfContainedText;

        Assert.False(_publish.CanTrim);
        Assert.Equal("WPF does not support trimming", _publish.TrimNote);
        _publish.Trimmed = true;
        Assert.False(_publish.Trimmed);
        Assert.DoesNotContain("PublishTrimmed", _publish.CommandLine);
    }

    [Fact]
    public async Task TheCommandShownIsTheOneThatRunsAndTheResultIsSummarized()
    {
        await _publish.OpenAsync(_projectPath);
        _publish.Deployment = PublishViewModel.SelfContainedText;
        _publish.ReadyToRun = true;
        var shown = _publish.CommandLine;
        var folder = Path.Combine(_folder, "bin", "Release", "net8.0-windows", "win-x64", "publish");
        _host.Writes = [("ShopApp.exe", 4000), ("ShopApp.dll", 1000)];

        await _publish.PublishCommand.ExecuteAsync(null);

        var run = Assert.Single(_host.Runs);
        Assert.Equal(shown, run.CommandLine);
        Assert.Equal(_publish.Arguments, run.Arguments);
        Assert.Contains("--self-contained", run.Arguments);
        Assert.True(_publish.HasResult);
        Assert.True(_publish.Succeeded);
        Assert.Equal(folder, _publish.ResultFolder);
        Assert.StartsWith("2 files", _publish.ResultSummary);
        Assert.Equal("Program: ShopApp.exe", _publish.ResultExecutable);
        Assert.Equal(["ShopApp.exe", "ShopApp.dll"], _publish.LargestFiles.Select(file => file.Path));
        Assert.Equal("", _publish.Comparison);

        _publish.OpenFolderCommand.Execute(null);
        _publish.CopyPathCommand.Execute(null);
        Assert.Equal([folder], _desktop.Revealed);
        Assert.Equal([folder], _desktop.Copied);

        // The second publish of the same settings is compared with the first.
        _host.Writes = [("ShopApp.exe", 2000)];
        await _publish.PublishCommand.ExecuteAsync(null);
        Assert.Contains("smaller", _publish.Comparison);
    }

    [Fact]
    public async Task AFolderProfileIsUsedAndRoundTripsWhenSaved()
    {
        var path = WriteProfile("FolderProfile", FolderProfile);
        await _publish.OpenAsync(_projectPath);

        Assert.Equal("FolderProfile", _publish.SelectedProfile!.Name);
        Assert.Equal("win-x64", _publish.Runtime!.Id);
        Assert.Equal(["publish", _projectPath, "-c", "Release", "-p:PublishProfile=FolderProfile", "-p:DeleteExistingFiles=false"], _publish.Arguments);

        _publish.ReadyToRun = true;
        Assert.Contains("-p:PublishReadyToRun=true", _publish.Arguments);
        await _publish.SaveProfileCommand.ExecuteAsync(null);

        var text = File.ReadAllText(path);
        Assert.Equal(FolderProfile.Replace("<PublishReadyToRun>false<", "<PublishReadyToRun>true<", StringComparison.Ordinal), text);
        Assert.Equal(path, _host.WrittenProfile);
        // The profile now says it, so nothing more is passed.
        Assert.Equal("FolderProfile", _publish.SelectedProfile!.Name);
        Assert.DoesNotContain("-p:PublishReadyToRun=true", _publish.Arguments);
    }

    [Fact]
    public async Task SaveAsWritesANewProfileThatIsThenChosen()
    {
        await _publish.OpenAsync(_projectPath);
        _publish.SingleFile = true;
        _dialogs.Prompts.Enqueue("Release x64");

        await _publish.SaveProfileAsCommand.ExecuteAsync(null);

        Assert.True(File.Exists(PublishProfiles.PathOf(_folder, "Release x64")));
        Assert.Equal("Release x64", _publish.SelectedProfile!.Name);
        Assert.True(_publish.SingleFile);
        Assert.Equal(["publish", _projectPath, "-c", "Release", "-p:PublishProfile=Release x64", "-p:DeleteExistingFiles=false"], _publish.Arguments);
    }

    [Fact]
    public async Task AProfileThatPublishesAnotherWayCannotBeRun()
    {
        WriteProfile("ClickOnceProfile", "<Project>\r\n  <PropertyGroup>\r\n    <PublishProtocol>ClickOnce</PublishProtocol>\r\n  </PropertyGroup>\r\n</Project>");
        await _publish.OpenAsync(_projectPath);

        _publish.SelectedProfile = _publish.Profiles.Single(choice => choice.Name == "ClickOnceProfile");

        Assert.Contains("not supported here", _publish.ProfileProblem);
        Assert.False(_publish.PublishCommand.CanExecute(null));
        Assert.False(_publish.SaveProfileCommand.CanExecute(null));
    }

    [Fact]
    public async Task AFailedPublishShowsItsFirstErrorsAndLeadsToProblems()
    {
        await _publish.OpenAsync(_projectPath);
        var error = new WorkspaceDiagnostic("NETSDK1047", "Assets file has no target for net8.0-windows/win-x64.", "Error", _projectPath, 3, 1, 0, 0);
        _host.Result = new BuildResult(1, false, [error, error with { Severity = "Warning", Id = "CS0168" }]);

        await _publish.PublishCommand.ExecuteAsync(null);

        Assert.True(_publish.HasResult);
        Assert.False(_publish.Succeeded);
        Assert.Contains("failed", _publish.ResultTitle);
        var shown = Assert.Single(_publish.Errors);
        Assert.Contains("NETSDK1047", shown);
        _publish.ShowProblemsCommand.Execute(null);
        Assert.True(_host.ProblemsShown);
        Assert.False(_publish.IsOpen);
    }

    [Fact]
    public async Task NothingPublishesWhileABuildRuns()
    {
        await _publish.OpenAsync(_projectPath);
        _host.IsBusy = true;
        _publish.HostBusyChanged();

        Assert.False(_publish.PublishCommand.CanExecute(null));
        Assert.NotEqual("", _publish.BusyNote);
        _host.IsBusy = false;
        _publish.HostBusyChanged();
        Assert.True(_publish.PublishCommand.CanExecute(null));
    }

    [Fact]
    public async Task DeletingFirstListsTheFilesAndWaitsBeforeDeletingAnything()
    {
        await _publish.OpenAsync(_projectPath);
        var folder = Path.Combine(_folder, "bin", "Release", "net8.0-windows", "publish");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Old.dll"), "old");
        _host.History = [PublishHistoryRecord.Create(PublishHistoryRecord.KeyOf(_projectPath, null), folder, DateTimeOffset.Now, [new("Old.dll", 3)])];
        _host.Writes = [("ShopApp.exe", 10)];
        _publish.DeleteExistingFiles = true;

        var running = _publish.PublishCommand.ExecuteAsync(null);
        await WaitFor(() => _publish.IsConfirmingDelete);

        Assert.Equal(["Old.dll"], _publish.DeleteFiles.Select(file => file.Path));
        Assert.Contains("1 file", _publish.DeleteSummary);
        Assert.True(File.Exists(Path.Combine(folder, "Old.dll")));
        Assert.Empty(_host.Runs);

        _publish.ConfirmDeleteCommand.Execute(null);
        await running;

        Assert.False(File.Exists(Path.Combine(folder, "Old.dll")));
        Assert.Single(_host.Runs);
        Assert.True(_publish.Succeeded);
    }

    [Fact]
    public async Task DeletingFirstRefusesAFolderWithFilesNoPublishWrote()
    {
        await _publish.OpenAsync(_projectPath);
        var folder = Path.Combine(_folder, "bin", "Release", "net8.0-windows", "publish");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "mine");
        _publish.DeleteExistingFiles = true;

        await _publish.PublishCommand.ExecuteAsync(null);

        Assert.Contains("did not write", _publish.Error);
        Assert.True(File.Exists(Path.Combine(folder, "notes.txt")));
        Assert.Empty(_host.Runs);
        Assert.False(_publish.IsConfirmingDelete);
    }

    [Fact]
    public async Task KeepingTheFilesStopsWithoutPublishing()
    {
        await _publish.OpenAsync(_projectPath);
        var folder = Path.Combine(_folder, "bin", "Release", "net8.0-windows", "publish");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Old.dll"), "old");
        _host.History = [PublishHistoryRecord.Create(PublishHistoryRecord.KeyOf(_projectPath, null), folder, DateTimeOffset.Now, [new("Old.dll", 3)])];
        _publish.DeleteExistingFiles = true;

        var running = _publish.PublishCommand.ExecuteAsync(null);
        await WaitFor(() => _publish.IsConfirmingDelete);
        _publish.KeepFilesCommand.Execute(null);
        await running;

        Assert.True(File.Exists(Path.Combine(folder, "Old.dll")));
        Assert.Empty(_host.Runs);
        Assert.False(_publish.HasResult);
    }

    [Fact]
    public async Task AFileAlreadyInTheFolderIsNotRecordedAsThePublishsAndCannotBeDeletedNextTime()
    {
        await _publish.OpenAsync(_projectPath);
        var folder = Path.Combine(_folder, "bin", "Release", "net8.0-windows", "publish");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "orders.db"), "the user's orders");
        _host.Writes = [("ShopApp.exe", 10)];

        await _publish.PublishCommand.ExecuteAsync(null);

        Assert.True(_publish.Succeeded);
        Assert.Equal(["ShopApp.exe"], Assert.Single(_host.History).Files);
        Assert.StartsWith("1 file", _publish.ResultSummary);
        Assert.Contains("1 file it did not write", _publish.ResultSummary);
        Assert.Equal(["ShopApp.exe"], _publish.LargestFiles.Select(file => file.Path));

        _publish.DismissResultCommand.Execute(null);
        _publish.DeleteExistingFiles = true;
        await _publish.PublishCommand.ExecuteAsync(null);

        Assert.Contains("orders.db", _publish.Error);
        Assert.True(File.Exists(Path.Combine(folder, "orders.db")));
        Assert.Single(_host.Runs);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("The condition was not met in time.");
            await Task.Delay(10);
        }
    }

    private sealed class Host(IReadOnlyList<WorkspaceProject> projects) : IPublishHost
    {
        public List<PublishRunRequest> Runs { get; } = [];
        public IReadOnlyList<(string Name, int Size)> Writes { get; set; } = [];
        public BuildResult Result { get; set; } = new(0, false, []);
        public IReadOnlyList<PublishHistoryRecord> History { get; set; } = [];
        public string? WrittenProfile { get; private set; }
        public bool ProblemsShown { get; private set; }
        public bool IsBusy { get; set; }

        public IReadOnlyList<WorkspaceProject> WorkspaceProjects => projects;
        public WorkspaceProject? StartupProject => projects[0];
        public IReadOnlyList<string> Configurations => ["Debug", "Release"];
        public IReadOnlyList<string> GuardedFolders => [];
        public Task<IReadOnlyList<PublishHistoryRecord>> LoadHistoryAsync(CancellationToken cancellationToken) => Task.FromResult(History);

        public Task SaveHistoryAsync(IReadOnlyList<PublishHistoryRecord> records)
        {
            History = records;
            return Task.CompletedTask;
        }

        /// <summary>Stands in for the shell and dotnet publish: runs the step before, then writes the files a publish would.</summary>
        public async Task<BuildResult?> PublishAsync(PublishRunRequest request, CancellationToken cancel)
        {
            if (!await request.BeforeRunAsync(cancel)) return null;
            Runs.Add(request);
            var output = request.Arguments.ToList().IndexOf("-o") is var at and >= 0 ? request.Arguments[at + 1] : null;
            if (output is not null && Result.ExitCode == 0)
            {
                Directory.CreateDirectory(output);
                foreach (var (name, size) in Writes) File.WriteAllBytes(Path.Combine(output, name), new byte[size]);
            }
            return Result;
        }

        public Task ProfileWrittenAsync(string path)
        {
            WrittenProfile = path;
            return Task.CompletedTask;
        }

        public void ShowProblems() => ProblemsShown = true;
    }
}
