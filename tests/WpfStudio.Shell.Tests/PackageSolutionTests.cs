using System.Net;
using System.Text;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Packages;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;

namespace WpfStudio.Shell.Tests;

/// <summary>The Updates, Vulnerabilities and Consolidate tabs over the real service, with `dotnet` replaced by a fake that answers like SDK 10.0.405.</summary>
public sealed class PackageSolutionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("package solution ").FullName;
    private readonly string _solution, _app, _lib, _props;
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDesktop _desktop = new();
    private readonly List<(string Title, IReadOnlyList<FileChange> Changes, string Warnings)> _reviews = [];
    private bool _approve = true;
    private int _saves, _reloads;

    public PackageSolutionTests()
    {
        _solution = Path.Combine(_root, "Shop.slnx");
        File.WriteAllText(_solution, "<Solution />");
        _app = Project("App", "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <ItemGroup>\r\n    <PackageReference Include=\"Newtonsoft.Json\" />\r\n    <PackageReference Include=\"WindowsAzure.Storage\" />\r\n  </ItemGroup>\r\n</Project>\r\n");
        _lib = Project("Lib", "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <ItemGroup>\r\n    <PackageReference Include=\"Humanizer.Core\" Version=\"2.14.1\" />\r\n  </ItemGroup>\r\n</Project>\r\n");
        _props = Path.Combine(_root, "Directory.Packages.props");
        File.WriteAllText(_props, "<Project>\r\n  <PropertyGroup>\r\n    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>\r\n  </PropertyGroup>\r\n  <ItemGroup>\r\n    <PackageVersion Include=\"Newtonsoft.Json\" Version=\"12.0.1\" />\r\n    <PackageVersion Include=\"WindowsAzure.Storage\" Version=\"9.3.3\" />\r\n  </ItemGroup>\r\n</Project>\r\n");
    }

    public void Dispose() => Directory.Delete(_root, true);

    private string Project(string name, string text)
    {
        var path = Path.Combine(_root, name, name + ".csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private string Json(string path) => path.Replace("\\", "\\\\", StringComparison.Ordinal);

    private string Outdated => $$"""
        {"version":1,"parameters":"--outdated","sources":["https://api.nuget.org/v3/index.json"],"projects":[
          {"path":"{{Json(_app)}}","frameworks":[{"framework":"net10.0","topLevelPackages":[{"id":"Newtonsoft.Json","requestedVersion":"12.0.1","resolvedVersion":"12.0.1","latestVersion":"13.0.4"}]}]},
          {"path":"{{Json(_lib)}}","frameworks":[{"framework":"net10.0","topLevelPackages":[{"id":"Humanizer.Core","requestedVersion":"2.14.1","resolvedVersion":"2.14.1","latestVersion":"3.0.10"}]}]}]}
        """;

    private string Vulnerable => $$"""
        {"version":1,"parameters":"--vulnerable --include-transitive","sources":["https://api.nuget.org/v3/index.json"],"projects":[
          {"path":"{{Json(_lib)}}"},
          {"path":"{{Json(_app)}}","frameworks":[{"framework":"net10.0","transitivePackages":[{"id":"Newtonsoft.Json","resolvedVersion":"10.0.2","vulnerabilities":[{"severity":"High","advisoryurl":"https://github.com/advisories/GHSA-5crp-9r3c-p9vr"}]}]}]}]}
        """;

    private string Listed => $$"""
        {"version":1,"parameters":"","projects":[
          {"path":"{{Json(_app)}}","frameworks":[{"framework":"net10.0","topLevelPackages":[{"id":"Humanizer.Core","requestedVersion":"2.14.1","resolvedVersion":"2.14.1"}]}]},
          {"path":"{{Json(_lib)}}","frameworks":[{"framework":"net10.0","topLevelPackages":[{"id":"Humanizer.Core","requestedVersion":"3.0.10","resolvedVersion":"3.0.10"}]}]}]}
        """;

    private FakeRunner _runner = new((_, _) => Task.FromResult(new PackageProcessResult(0, "")));

    private PackagesViewModel Create(Func<IReadOnlyList<string>, CancellationToken, Task<PackageProcessResult>>? list = null, string sdk = "10.0.405", int restoreExit = 0)
    {
        var runner = _runner = new FakeRunner(async (args, token) => args[0] switch
        {
            "--version" => new(0, sdk + "\n"),
            "nuget" => new(0, "E https://api.nuget.org/v3/index.json\n"),
            "restore" => new(restoreExit, restoreExit == 0 ? "Restored." : "", restoreExit == 0 ? "" : "error NU1102: Unable to find package"),
            "list" when list is not null => await list(args, token),
            "list" => new(0, args.Contains("--outdated") ? Outdated : args.Contains("--vulnerable") ? Vulnerable : args.Contains("--deprecated") ? "{\"version\":1,\"projects\":[]}" : Listed),
            _ => new(0, "")
        });
        var service = new NuGetPackageService(new HttpClient(new HttpStub()), runner);
        var vm = new PackagesViewModel(service, _dialogs, () =>
        {
            _saves++;
            return Task.FromResult(true);
        }, () =>
        {
            _reloads++;
            return Task.CompletedTask;
        },
            (title, changes, warnings) =>
            {
                _reviews.Add((title, changes, warnings));
                return Task.FromResult(_approve);
            }, _desktop);
        vm.SetWorkspace(new(_solution, "10.0.405", [new("app", "App", _app, "net10.0", null, true, []), new("lib", "Lib", _lib, "net10.0", null, false, [])], []));
        return vm;
    }

    [Fact]
    public void TheScopeDropdownStartsWithTheSolutionButAProjectStaysSelected()
    {
        using var vm = Create();
        Assert.Equal(PackagesViewModel.SolutionScopeId, vm.Projects[0].Id);
        Assert.Equal("Entire solution (2 projects)", vm.Projects[0].Name);
        Assert.Equal("App", vm.SelectedProject!.Name);
        vm.SelectedProject = vm.Projects[0];
        Assert.True(vm.IsSolutionScope);
        Assert.False(vm.RefreshCommand.CanExecute(null));
        Assert.True(vm.CheckUpdatesCommand.CanExecute(null));
        Assert.True(vm.ConvertToCentralCommand.CanExecute(null));
    }

    [Fact]
    public async Task UpdatesFillFromTheSolutionListingWithTheChosenOffer()
    {
        using var vm = Create();
        var runner = _runner;
        vm.SelectedProject = vm.Projects[0];
        vm.SelectedOffer = vm.OfferChoices.Single(choice => choice.Range == PackageUpdateRange.Minor);
        vm.IncludeUpdatePrerelease = true;
        await vm.CheckUpdatesCommand.ExecuteAsync(null);
        Assert.Equal(["Humanizer.Core", "Newtonsoft.Json"], vm.Updates.Select(row => row.Id));
        Assert.Equal("13.0.4", vm.Updates[1].TargetVersion);
        var list = runner.Calls.Single(call => call.Args[0] == "list").Args;
        Assert.Equal(["list", _solution, "package", "--outdated", "--include-prerelease", "--highest-minor", "--format", "json", "--output-version", "1", "--no-restore"], list);
        Assert.Equal(_root, runner.Calls.Single(call => call.Args[0] == "list").Directory);
        Assert.Contains("2 packages have newer versions in the solution", vm.UpdatesSummary);
        Assert.Single(vm.Sources);
    }

    [Fact]
    public async Task ChoosingAnotherScopeEmptiesTheListsOfTheSolution()
    {
        using var vm = Create();
        vm.SelectedProject = vm.Projects[0];
        await vm.CheckUpdatesCommand.ExecuteAsync(null);
        await vm.CheckVulnerabilitiesCommand.ExecuteAsync(null);
        await vm.CheckConsolidationCommand.ExecuteAsync(null);
        Assert.True(vm.UpdateAllCommand.CanExecute(null));
        Assert.NotEmpty(vm.Vulnerabilities);
        Assert.NotEmpty(vm.Consolidation);
        vm.SelectedProject = vm.Projects[2];
        Assert.Equal((0, 0, 0), (vm.Updates.Count, vm.Vulnerabilities.Count, vm.Consolidation.Count));
        Assert.False(vm.UpdateAllCommand.CanExecute(null));
        Assert.StartsWith("Not checked yet", vm.UpdatesSummary, StringComparison.Ordinal);
        await vm.UpdateAllCommand.ExecuteAsync(null);
        Assert.Empty(_reviews);
        Assert.Contains("Version=\"2.14.1\"", await File.ReadAllTextAsync(_lib));
    }

    [Fact]
    public async Task UpdateSelectedIsOneReviewedEditAndOneRestore()
    {
        using var vm = Create();
        var runner = _runner;
        vm.SelectedProject = vm.Projects[0];
        await vm.CheckUpdatesCommand.ExecuteAsync(null);
        Assert.False(vm.UpdateSelectedCommand.CanExecute(null));
        foreach (var row in vm.Updates) row.IsSelected = true;
        Assert.True(vm.UpdateSelectedCommand.CanExecute(null));
        var propsBefore = await File.ReadAllTextAsync(_props);
        await vm.UpdateSelectedCommand.ExecuteAsync(null);
        var review = Assert.Single(_reviews);
        Assert.Equal("Update 2 packages", review.Title);
        // The central version for App and the project's own version for Lib, nothing else.
        Assert.Equal([_props, _lib], review.Changes.Select(change => change.Path).Order(StringComparer.Ordinal));
        Assert.Equal(propsBefore.Replace("12.0.1", "13.0.4", StringComparison.Ordinal), await File.ReadAllTextAsync(_props));
        Assert.Contains("Version=\"3.0.10\"", await File.ReadAllTextAsync(_lib));
        Assert.Equal(1, _saves);
        var restore = Assert.Single(runner.Calls, call => call.Args[0] == "restore");
        Assert.Equal(_solution, restore.Args[1]);
        Assert.Equal(1, _reloads);
        Assert.Contains("Restore completed", vm.Status);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task DecliningTheReviewWritesAndRestoresNothing()
    {
        using var vm = Create();
        var runner = _runner;
        _approve = false;
        await vm.CheckUpdatesCommand.ExecuteAsync(null);
        var before = await File.ReadAllTextAsync(_props);
        await vm.UpdateAllCommand.ExecuteAsync(null);
        Assert.Single(_reviews);
        Assert.Equal(before, await File.ReadAllTextAsync(_props));
        Assert.DoesNotContain(runner.Calls, call => call.Args[0] == "restore");
        Assert.Equal(0, _reloads);
        Assert.Contains("Nothing was written", vm.Status);
    }

    [Fact]
    public async Task AFailedRestoreOffersToPutTheFilesBack()
    {
        using var vm = Create(restoreExit: 1);
        _dialogs.Confirm = true;
        await vm.CheckUpdatesCommand.ExecuteAsync(null);
        var before = await File.ReadAllBytesAsync(_props);
        await vm.UpdateAllCommand.ExecuteAsync(null);
        Assert.Equal("Restore failed", Assert.Single(_dialogs.Confirmations));
        Assert.Equal(before, await File.ReadAllBytesAsync(_props));
        Assert.Contains("undone", vm.Status);
        Assert.Contains("NU1102", vm.Output);
        Assert.Equal(1, _reloads);
    }

    [Fact]
    public async Task AnOldSdkIsNamedInsteadOfRunningTheList()
    {
        using var vm = Create(sdk: "6.0.428");
        var runner = _runner;
        await vm.CheckVulnerabilitiesCommand.ExecuteAsync(null);
        Assert.Contains("7.0.200", vm.Status);
        Assert.Contains("6.0.428", vm.Status);
        Assert.DoesNotContain(runner.Calls, call => call.Args[0] == "list");
    }

    [Fact]
    public async Task ACheckCanBeCancelled()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var vm = Create(list: async (_, token) =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return new(0, "");
        });
        var checking = vm.CheckUpdatesCommand.ExecuteAsync(null);
        await entered.Task;
        Assert.True(vm.IsBusy);
        Assert.False(vm.UpdateAllCommand.CanExecute(null));
        vm.CancelCommand.Execute(null);
        await checking.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(vm.IsBusy);
        Assert.Contains("cancelled", vm.Status);
        Assert.Empty(vm.Updates);
    }

    [Fact]
    public async Task ATransitiveVulnerabilityNamesWhatBringsItInAndIsFixedWithADirectReference()
    {
        Directory.CreateDirectory(Path.Combine(_root, "App", "obj"));
        await File.WriteAllTextAsync(Path.Combine(_root, "App", "obj", "project.assets.json"), """
            {"version":3,"targets":{"net10.0":{"Newtonsoft.Json/10.0.2":{"type":"package"},"WindowsAzure.Storage/9.3.3":{"type":"package","dependencies":{"Newtonsoft.Json":"10.0.2"}}}},
             "projectFileDependencyGroups":{"net10.0":["WindowsAzure.Storage >= 9.3.3"]}}
            """);
        File.WriteAllText(_props, File.ReadAllText(_props).Replace("    <PackageVersion Include=\"Newtonsoft.Json\" Version=\"12.0.1\" />\r\n", "", StringComparison.Ordinal));
        File.WriteAllText(_app, File.ReadAllText(_app).Replace("    <PackageReference Include=\"Newtonsoft.Json\" />\r\n", "", StringComparison.Ordinal));
        using var vm = Create();
        vm.SelectedProject = vm.Projects[0];
        await vm.CheckVulnerabilitiesCommand.ExecuteAsync(null);
        var row = Assert.Single(vm.Vulnerabilities);
        Assert.Equal(1, vm.VulnerabilityCount);
        Assert.True(vm.HasVulnerabilities);
        Assert.True(row.IsTransitive);
        Assert.Equal("Add direct reference", row.FixLabel);
        Assert.Equal("Brought in by WindowsAzure.Storage in App", row.BroughtInBy);
        Assert.False(vm.FixVulnerabilityCommand.CanExecute(row));
        row.TargetVersion = "13.0.4";
        Assert.True(vm.FixVulnerabilityCommand.CanExecute(row));
        vm.OpenAdvisoryCommand.Execute(row.AdvisoryUrls[0]);
        Assert.Equal(["https://github.com/advisories/GHSA-5crp-9r3c-p9vr"], _desktop.Opened);
        await vm.FixVulnerabilityCommand.ExecuteAsync(row);
        Assert.Contains("<PackageReference Include=\"Newtonsoft.Json\" />", await File.ReadAllTextAsync(_app));
        Assert.Contains("<PackageVersion Include=\"Newtonsoft.Json\" Version=\"13.0.4\" />", await File.ReadAllTextAsync(_props));
        Assert.Equal(2, Assert.Single(_reviews).Changes.Count);
    }

    [Fact]
    public async Task ConsolidationSetsEveryProjectToTheChosenVersion()
    {
        File.WriteAllText(_app, "<Project>\r\n  <PropertyGroup>\r\n    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>\r\n  </PropertyGroup>\r\n  <ItemGroup>\r\n    <PackageReference Include=\"Humanizer.Core\" Version=\"2.14.1\" />\r\n  </ItemGroup>\r\n</Project>\r\n");
        File.WriteAllText(_lib, File.ReadAllText(_lib).Replace("2.14.1", "3.0.10", StringComparison.Ordinal));
        using var vm = Create();
        vm.SelectedProject = vm.Projects[0];
        await vm.CheckConsolidationCommand.ExecuteAsync(null);
        var row = Assert.Single(vm.Consolidation);
        Assert.Equal(["3.0.10", "2.14.1"], row.Versions);
        Assert.Equal("3.0.10", row.TargetVersion);
        await vm.ConsolidateCommand.ExecuteAsync(row);
        Assert.Equal(_app, Assert.Single(Assert.Single(_reviews).Changes).Path);
        Assert.Contains("Version=\"3.0.10\"", await File.ReadAllTextAsync(_app));
    }

    [Fact]
    public async Task TheCheckOnOpenRunsOnlyWhenTurnedOnAndOnlyForTheLoadedModel()
    {
        var settings = Path.Combine(_root, "settings");
        var runner = new FakeRunner((args, _) => Task.FromResult(args[0] switch
        {
            "--version" => new PackageProcessResult(0, "10.0.405"),
            "list" => new PackageProcessResult(0, Vulnerable),
            _ => new PackageProcessResult(0, "")
        }));
        await new WpfStudio.Core.Packages.PackageSettingsStore(settings).SaveAsync(new() { CheckVulnerabilitiesOnOpen = true });
        using var service = new NuGetPackageService(new HttpClient(new HttpStub()), runner, new WpfStudio.Core.Packages.PackageSettingsStore(settings));
        using var vm = new PackagesViewModel(service, _dialogs, () => Task.FromResult(true), () => Task.CompletedTask);
        var reported = new List<string>();
        // The status line is raised last, once the whole check has finished, so it is what to wait for.
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.Messenger.Register<object, PackageStatusReportedMessage>(this, (_, message) =>
        {
            if (!ReferenceEquals(message.Source, vm))
            {
                return;
            }
            lock (reported)
            {
                reported.Add(message.Status);
            }
            finished.TrySetResult();
        });
        WorkspaceProject[] projects = [new("app", "App", _app, "net10.0", null, true, [])];
        vm.SetWorkspace(new(_solution, "10.0.405", projects, [], Cached: true));
        await Task.Delay(500);
        Assert.Empty(runner.Calls);
        vm.SetWorkspace(new(_solution, "10.0.405", projects, []));
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Single(vm.Vulnerabilities);
        Assert.True(vm.CheckVulnerabilitiesOnOpen);
        Assert.Equal(_solution, runner.Calls.Single(call => call.Args[0] == "list").Args[1]);
        Assert.Contains("1 vulnerable package found", Assert.Single(reported));
    }

    [Fact]
    public async Task TransitivePackagesAppearReadOnlyInInstalled()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Lib", "obj"));
        await File.WriteAllTextAsync(Path.Combine(_root, "Lib", "obj", "project.assets.json"), """
            {"version":3,"targets":{"net10.0":{"Humanizer.Core/2.14.1":{"type":"package","dependencies":{"Extra":"1.0.0"}},"Extra/1.0.0":{"type":"package"}}},
             "projectFileDependencyGroups":{"net10.0":["Humanizer.Core >= 2.14.1"]}}
            """);
        var installed = """{"version":1,"projects":[{"frameworks":[{"framework":"net10.0","topLevelPackages":[{"id":"Humanizer.Core","requestedVersion":"2.14.1","resolvedVersion":"2.14.1"}]}]}]}""";
        using var vm = Create(list: (_, _) => Task.FromResult(new PackageProcessResult(0, installed)));
        vm.SelectedProject = vm.Projects.Single(project => project.Name == "Lib");
        vm.ShowTransitive = true;
        await vm.ActivateAsync();
        var transitive = Assert.Single(vm.Installed, package => package.IsTransitive);
        Assert.Equal("Extra", transitive.Id);
        Assert.Equal("Transitive, brought in by Humanizer.Core · net10.0", transitive.Detail);
        Assert.False(vm.RemovePackageCommand.CanExecute(transitive));
        vm.ShowTransitive = false;
        Assert.DoesNotContain(vm.Installed, package => package.IsTransitive);
    }

    private sealed class FakeRunner(Func<IReadOnlyList<string>, CancellationToken, Task<PackageProcessResult>> run) : IPackageProcessRunner
    {
        public List<(string Directory, IReadOnlyList<string> Args)> Calls { get; } = [];

        public Task<PackageProcessResult> RunAsync(string directory, IReadOnlyList<string> arguments, IProgress<string>? output, CancellationToken cancellationToken)
        {
            lock (Calls) Calls.Add((directory, arguments));
            return run(arguments, cancellationToken);
        }
    }

    private sealed class HttpStub : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") });
    }

    private sealed class FakeDialogs : IUserDialogService
    {
        public bool Confirm { get; set; }
        public List<string> Confirmations { get; } = [];

        public Task<bool> ConfirmAsync(string title, string message)
        {
            Confirmations.Add(title);
            return Task.FromResult(Confirm);
        }

        public Task<SaveDecision> AskSaveAsync(string documentName) => Task.FromResult(SaveDecision.Cancel);
        public Task<string?> PromptAsync(string title, string message, string defaultValue = "") => Task.FromResult<string?>(null);
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;
    }

    private sealed class FakeDesktop : IDesktopService
    {
        public List<string> Opened { get; } = [];
        public void Reveal(string path) { }
        public void OpenUrl(string url) => Opened.Add(url);
    }
}
