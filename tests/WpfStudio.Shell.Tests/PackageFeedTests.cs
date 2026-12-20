using System.Net;
using System.Reflection;
using System.Text;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Packages;
using WpfStudio.Contracts;
using WpfStudio.Core.Packages;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Browse on any source, All sources, sign-in, the Sources tab and source mapping: the view models against a fake service, and the service
/// against a fake <c>dotnet</c> that answers with output captured from SDK 10.0.405. No test here reaches the network.
/// </summary>
public sealed class PackageFeedTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("package feeds ").FullName;
    private readonly string _project;

    public PackageFeedTests()
    {
        _project = Path.Combine(_root, "App", "App.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(_project)!);
        File.WriteAllText(_project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
    }

    public void Dispose() => Directory.Delete(_root, true);

    /// <summary>A stand-in password made at run time from harmless parts, so no literal that looks like a secret is in the source.</summary>
    private static string Secret() => string.Concat("not", "-a-", "real", "-value-", Guid.NewGuid().ToString("N")[..6]);

    private static readonly PackageSource Public = new("nuget.org", "https://api.nuget.org/v3/index.json");
    private static readonly PackageSource Company = new("company", "https://pkgs.example.test/v3/index.json");
    private static readonly PackageSource Folder = new("local", @"C:\Packages");

    private PackagesViewModel Create(FakeFeedService service, FakeDialogs? dialogs = null, Func<Task<bool>>? save = null)
    {
        var vm = new PackagesViewModel(service, dialogs ?? new FakeDialogs(true), save ?? (() => Task.FromResult(true)), () => Task.CompletedTask);
        vm.SetWorkspace(new(_project, "10.0.405", [new("app", "App", _project, "net10.0", null, true, [])], []));
        return vm;
    }

    private static PackageSearchItem Item(string id, string version, string description = "") => new(id, version, description, "", 0, null, [version]);

    // ------------------------------------------------------------------ All sources

    [Fact]
    public async Task SeveralSourcesStartWithAllSourcesSelected()
    {
        using var vm = Create(new FakeFeedService { SourceList = [Public, Company] });
        await vm.ActivateAsync();
        Assert.Same(PackagesViewModel.AllSources, vm.Sources[0]);
        Assert.Same(PackagesViewModel.AllSources, vm.SelectedSource);
        Assert.Equal(3, vm.Sources.Count);
    }

    [Fact]
    public async Task OneSourceHasNoAllSourcesEntry()
    {
        using var vm = Create(new FakeFeedService { SourceList = [Company] });
        await vm.ActivateAsync();
        Assert.Equal([Company], vm.Sources);
    }

    [Fact]
    public async Task AllSourcesMergesByIdAndAFailingSourceDoesNotHideTheOthers()
    {
        var service = new FakeFeedService
        {
            SourceList = [Public, Company, Folder],
            SearchFeed = (source, _) => source.Name switch
            {
                "nuget.org" => Task.FromResult(new PackageFeedAnswer([Item("Shared", "1.0.0", "Public build"), Item("OnlyPublic", "3.0.0")], null)),
                "company" => Task.FromResult(new PackageFeedAnswer([Item("shared", "2.0.0", "Internal build")], null)),
                _ => Task.FromException<PackageFeedAnswer>(new InvalidOperationException("The path could not be resolved.")),
            },
        };
        using var vm = Create(service);
        await vm.ActivateAsync();
        vm.Query = "shared";
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.Equal(["Shared", "OnlyPublic"], vm.SearchResults.Select(item => item.Id));
        var shared = vm.SearchResults[0];
        Assert.Equal(("2.0.0", "Internal build", "From nuget.org, company"), (shared.Version, shared.Description, shared.SourcesLabel));
        Assert.Equal(["2.0.0", "1.0.0"], shared.Versions);
        var problem = Assert.Single(vm.SourceProblems);
        Assert.Equal("local", problem.Source);
        Assert.Contains("2 packages from 2 of 3 sources", vm.Status);
        Assert.False(vm.IsSearching);
        // Every source was asked, each in the project's folder.
        Assert.Equal(["company", "local", "nuget.org"], service.Searched.Select(call => call.Source.Name).Order(StringComparer.Ordinal));
        Assert.All(service.Searched, call => Assert.Equal(Path.GetDirectoryName(_project), call.Directory));
    }

    [Fact]
    public async Task AllSourcesSearchesOneFeedOnceEvenUnderTwoNames()
    {
        var service = new FakeFeedService { SourceList = [Public, Company, new("company-mirror", Company.Address.ToUpperInvariant())] };
        using var vm = Create(service);
        await vm.ActivateAsync();
        Assert.Equal([PackagesViewModel.AllSources, Public, Company], vm.Sources);
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.Equal(["company", "nuget.org"], service.Searched.Select(call => call.Source.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ASourceWithoutAnswersIsListedWithItsSentence()
    {
        var service = new FakeFeedService
        {
            SourceList = [Public, Company],
            SearchFeed = (source, _) => Task.FromResult(source == Company
                ? new PackageFeedAnswer([], PackageFeedSearch.Describe("Unable to load the service index for source https://pkgs.example.test/v3/index.json."))
                : new PackageFeedAnswer([Item("A", "1.0.0")], null)),
        };
        using var vm = Create(service);
        await vm.ActivateAsync();
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.Equal("A", Assert.Single(vm.SearchResults).Id);
        Assert.Equal("company: This source could not be reached. Check its address and your connection, then try again.", Assert.Single(vm.SourceProblems).Text);
        Assert.False(vm.NeedsSignIn);
    }

    [Fact]
    public async Task ChangingTheQueryCancelsTheSearchAndDropsItsLateAnswer()
    {
        var answer = new TaskCompletionSource<PackageFeedAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken seen = default;
        var service = new FakeFeedService { SourceList = [Company], SearchFeed = (_, token) => { seen = token; return answer.Task; } };
        using var vm = Create(service);
        await vm.ActivateAsync();
        vm.Query = "first";
        var searching = vm.SearchCommand.ExecuteAsync(null);
        Assert.True(vm.IsSearching);
        // The query box stays usable while a search runs.
        Assert.True(vm.IsNotBusy);
        vm.Query = "second";
        Assert.True(seen.IsCancellationRequested);
        answer.SetResult(new([Item("Stale", "1.0.0")], null));
        await searching;
        Assert.Empty(vm.SearchResults);
        Assert.False(vm.IsSearching);
        Assert.Contains("cancelled", vm.Status);
    }

    [Fact]
    public async Task ANewSearchReplacesTheRunningOne()
    {
        var first = new TaskCompletionSource<PackageFeedAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var service = new FakeFeedService
        {
            SourceList = [Company],
            SearchFeed = (_, _) => ++calls == 1 ? first.Task : Task.FromResult(new PackageFeedAnswer([Item("Fresh", "1.0.0")], null)),
        };
        using var vm = Create(service);
        await vm.ActivateAsync();
        var older = vm.SearchCommand.ExecuteAsync(null);
        Assert.True(vm.SearchCommand.CanExecute(null));
        await vm.SearchCommand.ExecuteAsync(null);
        first.SetResult(new([Item("Stale", "1.0.0")], null));
        await older;
        Assert.Equal("Fresh", Assert.Single(vm.SearchResults).Id);
        Assert.Contains("1 packages shown", vm.Status);
    }

    [Fact]
    public async Task LoadVersionsUnderAllSourcesJoinsEverySourceAndSkipsAFailingOne()
    {
        var service = new FakeFeedService
        {
            SourceList = [Public, Company, Folder],
            Versions = (source, _) => source.Name switch
            {
                "nuget.org" => Task.FromResult<IReadOnlyList<string>>(["1.0.0", "2.0.0"]),
                "company" => Task.FromResult<IReadOnlyList<string>>(["2.1.0-beta"]),
                _ => Task.FromException<IReadOnlyList<string>>(new InvalidOperationException("Unreachable")),
            },
        };
        using var vm = Create(service);
        await vm.ActivateAsync();
        vm.PackageId = "Shared";
        vm.IncludePrerelease = true;
        await vm.LoadVersionsCommand.ExecuteAsync(null);
        Assert.Equal(["2.1.0-beta", "2.0.0", "1.0.0"], vm.Versions);
        Assert.Equal("2.1.0-beta", vm.SelectedVersion);
    }

    // ------------------------------------------------------------------ sign-in

    [Fact]
    public async Task ASourceThatNeedsSignInOffersSignInAndTryAgain()
    {
        var calls = 0;
        var service = new FakeFeedService
        {
            SourceList = [Company],
            SearchFeed = (_, _) => Task.FromResult(++calls == 1
                ? new PackageFeedAnswer([], PackageFeedSearch.Describe("Unable to load the service index for source https://pkgs.example.test/v3/index.json.", sawSignInChallenge: true))
                : new PackageFeedAnswer([Item("Contoso.Core", "1.0.0")], null)),
        };
        using var vm = Create(service);
        var terminal = new List<(string Title, string Directory, IReadOnlyList<string> Args)>();
        vm.RunInTerminal = (title, directory, args) =>
        {
            terminal.Add((title, directory, args));
            return Task.CompletedTask;
        };
        await vm.ActivateAsync();
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.True(vm.NeedsSignIn);
        Assert.Equal(PackageFeedSearch.SignInSentence, vm.SignInText);
        Assert.Equal($"dotnet restore {(_project.Contains(' ') ? '"' + _project + '"' : _project)} --interactive", vm.SignInCommandText);
        Assert.Equal(PackageFeedSearch.SignInSentence, vm.Status);
        Assert.True(vm.SignInCommand.CanExecute(null));
        await vm.SignInCommand.ExecuteAsync(null);
        var run = Assert.Single(terminal);
        Assert.Equal(["restore", _project, "--interactive"], run.Args);
        Assert.Equal(Path.GetDirectoryName(_project), run.Directory);
        Assert.Contains("Try again", vm.Status);
        await vm.TryAgainCommand.ExecuteAsync(null);
        Assert.False(vm.NeedsSignIn);
        Assert.Equal("Contoso.Core", Assert.Single(vm.SearchResults).Id);
    }

    [Fact]
    public async Task WithoutATerminalTheSignInCommandIsShownToCopy()
    {
        var service = new FakeFeedService
        {
            SourceList = [Company],
            SearchFeed = (_, _) => Task.FromResult(new PackageFeedAnswer([], PackageFeedSearch.Describe("Response status code does not indicate success: 401 (Unauthorized)."))),
        };
        using var vm = Create(service);
        await vm.ActivateAsync();
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.True(vm.NeedsSignIn);
        Assert.False(vm.SignInCommand.CanExecute(null));
        Assert.Contains("--interactive", vm.SignInCommandText);
        Assert.True(vm.TryAgainCommand.CanExecute(null));
    }

    [Fact]
    public async Task UnderAllSourcesTheBannerNamesTheSourcesThatNeedSignIn()
    {
        var service = new FakeFeedService
        {
            SourceList = [Public, Company],
            SearchFeed = (source, _) => Task.FromResult(source == Company
                ? new PackageFeedAnswer([], PackageFeedSearch.Describe("401 (Unauthorized)"))
                : new PackageFeedAnswer([Item("A", "1.0.0")], null)),
        };
        using var vm = Create(service);
        await vm.ActivateAsync();
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.StartsWith("company needs you to sign in.", vm.SignInText);
        Assert.Single(vm.SearchResults);
    }

    [Fact]
    public async Task ChoosingAnotherProjectForgetsTheSignInState()
    {
        var other = Path.Combine(_root, "Lib", "Lib.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllText(other, "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        var service = new FakeFeedService { SourceList = [Company], SearchFeed = (_, _) => Task.FromResult(new PackageFeedAnswer([], PackageFeedSearch.Describe("403 (Forbidden)"))) };
        using var vm = new PackagesViewModel(service, new FakeDialogs(true), () => Task.FromResult(true), () => Task.CompletedTask);
        vm.SetWorkspace(new(_project, "10.0.405", [new("app", "App", _project, "net10.0", null, true, []), new("lib", "Lib", other, "net10.0", null, false, [])], []));
        await vm.ActivateAsync();
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.True(vm.NeedsSignIn);
        vm.SelectedProject = vm.Projects.Single(project => project.Name == "Lib");
        Assert.False(vm.NeedsSignIn);
        Assert.Empty(vm.SourceProblems);
    }

    // ------------------------------------------------------------------ the source remembered per workspace

    [Fact]
    public async Task TheChosenSourceIsRememberedForTheWorkspaceByName()
    {
        var service = new FakeFeedService { SourceList = [Public, Company] };
        using (var vm = Create(service))
        {
            await vm.ActivateAsync();
            vm.SelectedSource = vm.Sources.Single(source => source.Name == "company");
            await WaitUntilAsync(() => service.Saved?.SourceByWorkspace is not null);
        }
        Assert.Equal("company", service.Saved!.SourceByWorkspace![_project]);
        Assert.DoesNotContain(service.Saved.SourceByWorkspace.Values, value => value.Contains("://", StringComparison.Ordinal));
        var again = new FakeFeedService { SourceList = [Public, Company], Settings = service.Saved };
        using var reopened = Create(again);
        await reopened.ActivateAsync();
        Assert.Equal("company", reopened.SelectedSource!.Name);
    }

    [Fact]
    public async Task RememberingASourceKeepsTheOtherSettings()
    {
        var service = new FakeFeedService { SourceList = [Public, Company], Settings = new() { CheckVulnerabilitiesOnOpen = true } };
        using var vm = Create(service);
        await vm.ActivateAsync();
        Assert.True(vm.CheckVulnerabilitiesOnOpen);
        vm.SelectedSource = vm.Sources.Single(source => source.Name == "nuget.org");
        await WaitUntilAsync(() => service.Saved is not null);
        Assert.True(service.Saved!.CheckVulnerabilitiesOnOpen);
        vm.CheckVulnerabilitiesOnOpen = false;
        await WaitUntilAsync(() => service.Saved is { CheckVulnerabilitiesOnOpen: false });
        Assert.Equal("nuget.org", service.Saved!.SourceByWorkspace![_project]);
    }

    // ------------------------------------------------------------------ source mapping

    [Fact]
    public async Task TheDetailsSayWhereTheMappingRestoresAPackageFrom()
    {
        var service = new FakeFeedService
        {
            SourceList = [Public, Company],
            Config = PackageFeedConfig.Read([new("/repo/nuget.config", "<configuration><packageSourceMapping><packageSource key=\"nuget.org\"><package pattern=\"*\"/></packageSource><packageSource key=\"company\"><package pattern=\"Contoso.*\"/></packageSource></packageSourceMapping></configuration>")]),
            SearchFeed = (_, _) => Task.FromResult(new PackageFeedAnswer([Item("Contoso.Core", "1.0.0"), Item("Contoso.Data", "1.0.0"), Item("Other", "1.0.0")], null)),
        };
        using var vm = Create(service);
        await vm.ActivateAsync();
        vm.PackageId = "Contoso.Core";
        Assert.Equal("Source mapping: Contoso.Core is restored only from company (pattern Contoso.*).", vm.MappingNote);
        vm.SelectedSource = Public;
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.Contains("2 of them are mapped to other sources by packageSourceMapping, so restore will not take them from nuget.org.", vm.Status);
    }

    [Fact]
    public async Task WithoutAMappingThereIsNoNote()
    {
        using var vm = Create(new FakeFeedService { SourceList = [Company] });
        await vm.ActivateAsync();
        vm.PackageId = "Anything";
        Assert.Null(vm.MappingNote);
    }

    // ------------------------------------------------------------------ the Sources tab

    private static readonly PackageFeedTarget SolutionConfig = new("The solution's nuget.config", "/repo/nuget.config", true);
    private static readonly PackageFeedTarget UserConfig = new("Your user nuget.config", "/user/NuGet.Config", true);

    private FakeFeedService Managed() => new()
    {
        SourceList = [Public, Company],
        Listed = new([new("nuget.org", Public.Address, true, "/user/NuGet.Config"), new("company", Company.Address, true, "/repo/nuget.config"), new("old", @"C:\Old", false, null)],
            PackageFeedConfigChain.Empty, [SolutionConfig, UserConfig], null),
    };

    private async Task<(PackagesViewModel Vm, PackageFeedsViewModel Feeds)> ShowSourcesAsync(FakeFeedService service, FakeDialogs? dialogs = null)
    {
        var vm = Create(service, dialogs);
        await vm.ActivateAsync();
        vm.Feeds.Shown(true);
        await WaitUntilAsync(() => vm.Feeds.Sources.Count > 0 && !vm.Feeds.IsLoading);
        return (vm, vm.Feeds);
    }

    [Fact]
    public async Task TheTabListsEverySourceWithItsStateAndFileWhenShown()
    {
        var service = Managed();
        using var vm = Create(service);
        await vm.ActivateAsync();
        Assert.Equal(0, service.ListCount);
        vm.Feeds.Shown(true);
        await WaitUntilAsync(() => vm.Feeds.Sources.Count == 3);
        Assert.Equal(["Enabled", "Enabled", "Disabled"], vm.Feeds.Sources.Select(row => row.StateText));
        Assert.Equal("From /repo/nuget.config", vm.Feeds.Sources[1].FromText);
        Assert.Equal("Enable", vm.Feeds.Sources[2].ToggleLabel);
        Assert.Equal(SolutionConfig, vm.Feeds.SelectedTarget);
        Assert.Contains("3 sources, 2 enabled", vm.Feeds.Status);
        vm.Feeds.Shown(false);
        vm.Feeds.Shown(true);
        Assert.Equal(1, service.ListCount);
    }

    [Fact]
    public async Task DisableAndEnableNameTheSourceAndItsFileThenReadEverythingAgain()
    {
        var service = Managed();
        var (vm, feeds) = await ShowSourcesAsync(service);
        using (vm)
        {
            var reads = service.SourceReads;
            await feeds.ToggleCommand.ExecuteAsync(feeds.Sources[1]);
            await feeds.ToggleCommand.ExecuteAsync(feeds.Sources[2]);
            Assert.Equal([new PackageFeedChange(PackageFeedChangeKind.Disable, "company", "/repo/nuget.config"), new PackageFeedChange(PackageFeedChangeKind.Enable, "old", null)],
                service.Changes.Select(change => change.Change));
            Assert.True(service.SourceReads >= reads + 2);
            Assert.Equal("old is enabled.", feeds.Status);
            Assert.False(vm.IsBusy);
        }
    }

    [Fact]
    public async Task RemoveAsksFirstAndDoesNothingWhenDeclined()
    {
        var dialogs = new FakeDialogs(false);
        var service = Managed();
        var (vm, feeds) = await ShowSourcesAsync(service, dialogs);
        using (vm)
        {
            await feeds.RemoveCommand.ExecuteAsync(feeds.Sources[1]);
            Assert.Single(dialogs.Asked);
            Assert.Contains("company", dialogs.Asked[0]);
            Assert.Empty(service.Changes);
            dialogs.Answer = true;
            await feeds.RemoveCommand.ExecuteAsync(feeds.Sources[1]);
            Assert.Equal(new PackageFeedChange(PackageFeedChangeKind.Remove, "company", "/repo/nuget.config"), Assert.Single(service.Changes).Change);
        }
    }

    [Fact]
    public async Task AChangeWaitsForModifiedDocumentsToBeSaved()
    {
        var service = Managed();
        var vm = Create(service, save: () => Task.FromResult(false));
        using (vm)
        {
            await vm.ActivateAsync();
            vm.Feeds.Shown(true);
            await WaitUntilAsync(() => vm.Feeds.Sources.Count > 0);
            await vm.Feeds.ToggleCommand.ExecuteAsync(vm.Feeds.Sources[0]);
            Assert.Empty(service.Changes);
            Assert.Contains("could not be saved", vm.Feeds.Status);
        }
    }

    [Fact]
    public async Task AFailedChangeShowsTheSdkErrorLine()
    {
        var service = Managed();
        service.Change = (_, _) => Task.FromResult(new PackageProcessResult(1, "", "error: The name specified has already been added to the list of available package sources. Provide a unique name.\n"));
        var (vm, feeds) = await ShowSourcesAsync(service);
        using (vm)
        {
            await feeds.ToggleCommand.ExecuteAsync(feeds.Sources[0]);
            Assert.Equal("The name specified has already been added to the list of available package sources. Provide a unique name.", feeds.Problem);
        }
    }

    [Fact]
    public async Task TheNameIsCheckedAsItIsTyped()
    {
        var (vm, feeds) = await ShowSourcesAsync(Managed());
        using (vm)
        {
            Assert.Null(feeds.NameProblem);
            Assert.False(feeds.AddCommand.CanExecute(null));
            feeds.NewName = "Company";
            Assert.Contains("already exists", feeds.NameProblem);
            feeds.NewName = "Team feed";
            Assert.Null(feeds.NameProblem);
        }
    }

    [Fact]
    public async Task TheAddressIsCheckedAsItIsTyped()
    {
        var (vm, feeds) = await ShowSourcesAsync(Managed());
        using (vm)
        {
            feeds.NewName = "Team feed";
            Assert.False(feeds.AddCommand.CanExecute(null));
            feeds.NewAddress = "http://feed.example.test/v3/index.json";
            Assert.Null(feeds.AddressProblem);
            Assert.Contains("allowInsecureConnections", feeds.AddressWarning);
            Assert.True(feeds.AddCommand.CanExecute(null));
            feeds.NewAddress = Path.Combine(_root, "missing folder");
            Assert.Contains("does not exist", feeds.AddressProblem);
            Assert.False(feeds.AddCommand.CanExecute(null));
            Assert.False(feeds.AcceptsCredentials);
            feeds.NewAddress = _root;
            Assert.Null(feeds.AddressProblem);
            Assert.True(feeds.AddCommand.CanExecute(null));
        }
    }

    [Fact]
    public async Task CredentialsAreCheckedTogetherOnlyForAnHttpSource()
    {
        var (vm, feeds) = await ShowSourcesAsync(Managed());
        using (vm)
        {
            feeds.NewName = "Team feed";
            feeds.NewAddress = "https://pkgs.example.test/team/v3/index.json";
            feeds.NewUserName = "me";
            Assert.Contains("Enter the password", feeds.CredentialProblem);
            Assert.False(feeds.AddCommand.CanExecute(null));
            feeds.SetPassword(Secret());
            Assert.True(feeds.HasPassword);
            Assert.Null(feeds.CredentialProblem);
            Assert.True(feeds.AddCommand.CanExecute(null));
            // A folder takes no credentials: the boxes are disabled and ignored.
            feeds.NewAddress = _root;
            Assert.Null(feeds.CredentialProblem);
        }
    }

    [Fact]
    public async Task AddSendsThePasswordToTheServiceOnlyAndClearsItAfterwards()
    {
        var service = Managed();
        var (vm, feeds) = await ShowSourcesAsync(service);
        using (vm)
        {
            var password = Secret();
            var cleared = 0;
            feeds.Messenger.Register<object, PackageFeedPasswordClearedMessage>(this, (_, message) =>
            {
                if (ReferenceEquals(message.Source, feeds))
                {
                    cleared++;
                }
            });
            feeds.NewName = "Team feed";
            feeds.NewAddress = "https://pkgs.example.test/team/v3/index.json";
            feeds.NewUserName = "me";
            feeds.SelectedTarget = UserConfig;
            feeds.SetPassword(password);
            await feeds.AddCommand.ExecuteAsync(null);
            var (change, sent) = Assert.Single(service.Changes);
            Assert.Equal(new PackageFeedChange(PackageFeedChangeKind.Add, "Team feed", "/user/NuGet.Config", "https://pkgs.example.test/team/v3/index.json", "me"), change);
            Assert.Equal(password, sent);
            Assert.DoesNotContain(password, change.ToString());
            Assert.False(feeds.HasPassword);
            Assert.Equal(1, cleared);
            Assert.Equal(("", "", ""), (feeds.NewName, feeds.NewAddress, feeds.NewUserName));
            Assert.Equal("Team feed was added to /user/NuGet.Config.", feeds.Status);
            AssertNowhere(password, vm);
        }
    }

    [Fact]
    public async Task AFolderSourceIsAddedWithoutCredentials()
    {
        var service = Managed();
        var (vm, feeds) = await ShowSourcesAsync(service);
        using (vm)
        {
            feeds.NewName = "Local";
            feeds.NewUserName = "ignored";
            feeds.SetPassword(Secret());
            feeds.NewAddress = _root;
            await feeds.AddCommand.ExecuteAsync(null);
            var (change, sent) = Assert.Single(service.Changes);
            Assert.Equal(PackageFeedChangeKind.Add, change.Kind);
            Assert.Equal(_root, change.Address);
            Assert.Null(change.UserName);
            Assert.Null(sent);
        }
    }

    [Fact]
    public async Task AfterAChangeTheDropdownAndTheSearchAreReadAgain()
    {
        var service = Managed();
        var (vm, feeds) = await ShowSourcesAsync(service);
        using (vm)
        {
            vm.Query = "anything";
            await vm.SearchCommand.ExecuteAsync(null);
            var searches = service.Searched.Count;
            service.SourceList = [Company];
            await feeds.ToggleCommand.ExecuteAsync(feeds.Sources[0]);
            Assert.Equal([Company], vm.Sources);
            Assert.True(service.Searched.Count > searches);
        }
    }

    [Fact]
    public async Task ThePasswordNeverAppearsInWhatTheRealServiceReports()
    {
        var password = Secret();
        var runner = new EchoRunner();
        using var service = new NuGetPackageService(new HttpClient(new StatusStub(_ => (HttpStatusCode.OK, "{}"))), runner);
        var lines = new List<string>();
        var result = await service.ChangeFeedSourceAsync(_root, new(PackageFeedChangeKind.Add, "Team", Path.Combine(_root, "nuget.config"), "https://pkgs.example.test/v3/index.json", "me"),
            password, new SyncProgress(lines.Add), default);
        // The SDK got it...
        var args = Assert.Single(runner.Calls, call => call.Args.Contains("add")).Args;
        Assert.Equal(password, args[args.ToList().IndexOf("--password") + 1]);
        Assert.DoesNotContain("--store-password-in-clear-text", args);
        // ...and nothing that comes back holds it, though this runner repeats every argument.
        Assert.NotEmpty(lines);
        Assert.All(lines, line => Assert.DoesNotContain(password, line));
        Assert.Contains(lines, line => line.Contains("--password ***", StringComparison.Ordinal));
        Assert.DoesNotContain(password, result.Display);
        // The new config file holds no source and no credential of ours.
        Assert.Equal(PackageFeedConfig.NewFileText, File.ReadAllText(Path.Combine(_root, "nuget.config")));
    }

    [Fact]
    public async Task ThePasswordNeverAppearsInAnyTextThePaneShowsAfterARealAdd()
    {
        var password = Secret();
        var runner = new EchoRunner();
        using var service = new NuGetPackageService(new HttpClient(new StatusStub(_ => (HttpStatusCode.OK, "{}"))), runner);
        using var vm = new PackagesViewModel(service, new FakeDialogs(true), () => Task.FromResult(true), () => Task.CompletedTask);
        vm.SetWorkspace(new(_project, "10.0.405", [new("app", "App", _project, "net10.0", null, true, [])], []));
        await vm.ActivateAsync();
        vm.Feeds.Shown(true);
        await WaitUntilAsync(() => !vm.Feeds.IsLoading && vm.Feeds.Targets.Count > 0);
        vm.Feeds.NewName = "Team";
        vm.Feeds.NewAddress = "https://pkgs.example.test/v3/index.json";
        vm.Feeds.NewUserName = "me";
        // A file in the test's folder, never the machine's own config.
        vm.Feeds.SelectedTarget = new("Test", Path.Combine(_root, "nuget.config"), false);
        vm.Feeds.SetPassword(password);
        await vm.Feeds.AddCommand.ExecuteAsync(null);
        Assert.Contains(runner.Calls, call => call.Args.Contains(password));
        // The output arrives through Progress, which may post it a moment later.
        await WaitUntilAsync(() => vm.Output.Contains("--password ***", StringComparison.Ordinal) && vm.Output.Contains("Running", StringComparison.Ordinal));
        Assert.Contains("***", vm.Feeds.Problem);
        AssertNowhere(password, vm);
    }

    // ------------------------------------------------------------------ the service: direct or SDK, and its problems

    // dotnet package search … --format json --verbosity detailed, captured with SDK 10.0.405.
    private const string FolderHit = """
        {
          "version": 2,
          "problems": [],
          "searchResult": [
            {
              "sourceName": "local",
              "packages": [
                {
                  "id": "Demo.Feed.Pkg",
                  "latestVersion": "1.2.4",
                  "description": "A tiny package for a folder feed."
                }
              ]
            }
          ]
        }
        """;

    private const string ServiceIndexFailed = """
        {"version":2,"problems":[],"searchResult":[{"sourceName":"company","problems":[{"text":"Unable to load the service index for source https://pkgs.example.test/v3/index.json.","problemType":"Error"}],"packages":[]}]}
        """;

    [Fact]
    public async Task AFolderIsSearchedThroughTheSdkInTheProjectFolderByItsName()
    {
        var runner = new EchoRunner { Search = _ => new(0, FolderHit) };
        using var service = new NuGetPackageService(new HttpClient(new StatusStub(_ => throw new InvalidOperationException("A folder is never asked over HTTP."))), runner);
        var answer = await service.SearchFeedAsync(Folder, _root, "demo", prerelease: false, default);
        var item = Assert.Single(answer.Items);
        Assert.Equal(("Demo.Feed.Pkg", "1.2.4", "A tiny package for a folder feed."), (item.Id, item.Version, item.Description));
        Assert.Null(answer.Problem);
        var search = Assert.Single(runner.Calls, call => call.Args[0] == "package");
        Assert.Equal(_root, search.Directory);
        Assert.Equal(PackageFeedSearch.Arguments("local", "demo", false), search.Args);
    }

    [Fact]
    public async Task AV3SourceThatSearchesOverHttpIsSearchedDirectly()
    {
        var runner = new EchoRunner();
        using var service = new NuGetPackageService(new HttpClient(new StatusStub(uri => (HttpStatusCode.OK, uri.AbsolutePath == "/v3/index.json"
            ? """{"resources":[{"@id":"https://pkgs.example.test/query","@type":"SearchQueryService/3.5.0"}]}"""
            : """{"data":[{"id":"Direct","version":"1.0.0","versions":[{"version":"1.0.0"}]}]}"""))), runner);
        var answer = await service.SearchFeedAsync(Company, _root, "x", false, default);
        Assert.Equal("Direct", Assert.Single(answer.Items).Id);
        Assert.DoesNotContain(runner.Calls, call => call.Args[0] == "package");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task ASourceThatAnswers401Or403IsSearchedThroughTheSdkAndItsFailureMeansSignIn(HttpStatusCode status)
    {
        var runner = new EchoRunner { Search = _ => new(0, ServiceIndexFailed) };
        using var service = new NuGetPackageService(new HttpClient(new StatusStub(_ => (status, ""))), runner);
        var answer = await service.SearchFeedAsync(Company, _root, "x", false, default);
        Assert.Empty(answer.Items);
        Assert.True(answer.Problem!.NeedsSignIn);
        Assert.Contains(runner.Calls, call => call.Args[0] == "package" && call.Args.Contains("company"));
    }

    [Fact]
    public async Task AV2FeedIsSearchedThroughTheSdk()
    {
        var runner = new EchoRunner { Search = _ => new(0, FolderHit) };
        using var service = new NuGetPackageService(new HttpClient(new StatusStub(_ => (HttpStatusCode.OK, "<?xml version=\"1.0\"?><service/>"))), runner);
        var answer = await service.SearchFeedAsync(new("v2", "https://www.example.test/api/v2"), _root, "x", false, default);
        Assert.Single(answer.Items);
        Assert.Null(answer.Problem);
    }

    [Fact]
    public async Task AnOldSdkIsNamedWithoutRunningTheSearch()
    {
        var runner = new EchoRunner { Version = "8.0.100" };
        using var service = new NuGetPackageService(new HttpClient(new StatusStub(_ => (HttpStatusCode.OK, "{}"))), runner);
        var answer = await service.SearchFeedAsync(Folder, _root, "x", false, default);
        Assert.Equal(PackageFeedProblemKind.OldSdk, answer.Problem!.Kind);
        Assert.Equal("Searching this source needs .NET SDK 8.0.200 or newer. Install a newer SDK, or allow one in global.json, then try again.", answer.Problem.Sentence);
        Assert.DoesNotContain(runner.Calls, call => call.Args[0] == "package");
    }

    [Fact]
    public async Task AMissingCommandIsRememberedForTheSession()
    {
        var runner = new EchoRunner { Version = null, Search = _ => new(1, "", "Could not execute because the specified command or file was not found.\n") };
        using var service = new NuGetPackageService(new HttpClient(new StatusStub(_ => (HttpStatusCode.OK, "{}"))), runner);
        Assert.Equal(PackageFeedProblemKind.OldSdk, (await service.SearchFeedAsync(Folder, _root, "x", false, default)).Problem!.Kind);
        Assert.Equal(PackageFeedProblemKind.OldSdk, (await service.SearchFeedAsync(Folder, _root, "y", false, default)).Problem!.Kind);
        Assert.Single(runner.Calls, call => call.Args[0] == "package");
    }

    [Fact]
    public async Task VersionsOfAFolderComeFromAnExactMatch()
    {
        const string exact = """{"version":2,"problems":[],"searchResult":[{"sourceName":"local","packages":[{"id":"Demo.Feed.Pkg","version":"1.2.3"},{"id":"Demo.Feed.Pkg","version":"1.2.4"}]}]}""";
        var runner = new EchoRunner { Search = _ => new(0, exact) };
        using var service = new NuGetPackageService(new HttpClient(new StatusStub(_ => (HttpStatusCode.OK, "{}"))), runner);
        Assert.Equal(["1.2.4", "1.2.3"], await service.GetFeedVersionsAsync(Folder, _root, "Demo.Feed.Pkg", false, default));
        Assert.Contains("--exact-match", Assert.Single(runner.Calls, call => call.Args[0] == "package").Args);
    }

    [Fact]
    public async Task TheSourceListIsReadInDetailWithNamesAndFiles()
    {
        File.WriteAllText(Path.Combine(_root, "nuget.config"), "<configuration><packageSources><add key=\"company\" value=\"https://pkgs.example.test/v3/index.json\"/></packageSources></configuration>");
        var runner = new EchoRunner { List = "Registered Sources:\n  1.  company [Enabled]\n      https://pkgs.example.test/v3/index.json\n  2.  old [Disabled]\n      C:\\Old\n" };
        using var service = new NuGetPackageService(new HttpClient(new StatusStub(_ => (HttpStatusCode.OK, "{}"))), runner);
        var list = await service.ListFeedSourcesAsync(Path.GetDirectoryName(_project)!, _root, default);
        Assert.Equal(["company", "old"], list.Sources.Select(source => source.Name));
        Assert.Equal(Path.Combine(_root, "nuget.config"), list.Sources[0].ConfigFile);
        Assert.False(list.Sources[1].Enabled);
        Assert.Equal(Path.Combine(_root, "nuget.config"), list.Targets[0].Path);
        Assert.Equal(PackageFeedConfig.UserConfigPath(), list.Targets[^1].Path);
        Assert.Equal(["nuget", "list", "source", "--format", "Detailed"], Assert.Single(runner.Calls, call => call.Args[0] == "nuget").Args);
        // The dropdown shows the real names now.
        Assert.Equal([new PackageSource("company", "https://pkgs.example.test/v3/index.json")], NuGetPackageService.ParseSources(runner.List));
    }

    private const string OneFeedTwoNames = "Registered Sources:\n  1.  mirror [Disabled]\n      https://pkgs.example.test/v3/index.json\n  2.  company [Enabled]\n      HTTPS://pkgs.example.test/v3/index.json\n  3.  copy [Enabled]\n      https://pkgs.example.test/v3/index.json\n";

    [Fact]
    public void BrowseKeepsTheEnabledFeedWhenADisabledNameSharesItsAddress() =>
        // Disabled entries go first, then repeated addresses: one feed, searched once, under its first enabled name.
        Assert.Equal([new PackageSource("company", "HTTPS://pkgs.example.test/v3/index.json")], NuGetPackageService.ParseSources(OneFeedTwoNames));

    [Fact]
    public async Task TheSourcesTabListsEveryNameOfOneFeedSoEachCanBeManaged()
    {
        var runner = new EchoRunner { List = OneFeedTwoNames };
        using var service = new NuGetPackageService(new HttpClient(new StatusStub(_ => (HttpStatusCode.OK, "{}"))), runner);
        var list = await service.ListFeedSourcesAsync(Path.GetDirectoryName(_project)!, _root, default);
        Assert.Equal([("mirror", false), ("company", true), ("copy", true)], list.Sources.Select(source => (source.Name, source.Enabled)));
    }

    [Fact]
    public async Task WithoutANugetConfigANewOneBesideTheSolutionIsOffered()
    {
        var runner = new EchoRunner();
        using var service = new NuGetPackageService(new HttpClient(new StatusStub(_ => (HttpStatusCode.OK, "{}"))), runner);
        var list = await service.ListFeedSourcesAsync(_root, _root, default);
        var nearest = list.Targets[0];
        // A nuget.config above the temporary folder (on a developer machine) is offered instead; on CI there is none.
        if (!nearest.Exists) Assert.Equal(Path.Combine(_root, "nuget.config"), nearest.Path);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Every public string (and string list) the two view models and their rows expose holds no trace of the secret.</summary>
    private static void AssertNowhere(string secret, PackagesViewModel vm)
    {
        var seen = new List<string>();
        void Collect(object? item)
        {
            if (item is null) return;
            foreach (var property in item.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0))
            {
                object? value;
                try
                {
                    value = property.GetValue(item);
                }
                catch (TargetInvocationException)
                {
                    continue;
                }
                if (value is string text) seen.Add(text);
                else if (value is IEnumerable<string> texts) seen.AddRange(texts);
            }
        }
        Collect(vm);
        Collect(vm.Feeds);
        foreach (var row in vm.Feeds.Sources) Collect(row);
        foreach (var row in vm.SourceProblems) Collect(row);
        foreach (var target in vm.Feeds.Targets) Collect(target);
        Assert.NotEmpty(seen);
        Assert.All(seen, text => Assert.DoesNotContain(secret, text));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("The condition did not become true.");
            await Task.Delay(10);
        }
    }

    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    private sealed class FakeDialogs(bool answer) : IUserDialogService
    {
        public bool Answer { get; set; } = answer;
        public List<string> Asked { get; } = [];

        public Task<bool> ConfirmAsync(string title, string message)
        {
            Asked.Add(message);
            return Task.FromResult(Answer);
        }

        public Task<SaveDecision> AskSaveAsync(string documentName) => Task.FromResult(SaveDecision.Cancel);
        public Task<string?> PromptAsync(string title, string message, string defaultValue = "") => Task.FromResult<string?>(null);
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;
    }

    private sealed class StatusStub(Func<Uri, (HttpStatusCode Status, string Body)> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (status, body) = respond(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    /// <summary>A fake dotnet that repeats every argument it gets on standard output and standard error, the worst a command could do.</summary>
    private sealed class EchoRunner : IPackageProcessRunner
    {
        public List<(string Directory, IReadOnlyList<string> Args)> Calls { get; } = [];
        public string? Version { get; init; } = "10.0.405";
        public string List { get; init; } = "No sources found.";
        public Func<IReadOnlyList<string>, PackageProcessResult>? Search { get; init; }

        public Task<PackageProcessResult> RunAsync(string directory, IReadOnlyList<string> arguments, IProgress<string>? output, CancellationToken cancellationToken)
        {
            lock (Calls) Calls.Add((directory, arguments));
            if (arguments[0] == "--version") return Task.FromResult(Version is null ? new PackageProcessResult(1, "", "error") : new PackageProcessResult(0, Version + "\n"));
            if (arguments[0] == "package") return Task.FromResult(Search?.Invoke(arguments) ?? new PackageProcessResult(0, "{}"));
            if (arguments is ["nuget", "list", ..]) return Task.FromResult(new PackageProcessResult(0, List));
            if (arguments[0] == "list") return Task.FromResult(new PackageProcessResult(0, "{\"version\":1,\"projects\":[]}"));
            var echo = string.Join(" ", arguments);
            output?.Report("Running " + echo);
            return Task.FromResult(new PackageProcessResult(1, "out: " + echo, "error: " + echo));
        }
    }

    /// <summary>The package service as the view models use it, with every source call recorded.</summary>
    private sealed class FakeFeedService : INuGetPackageService
    {
        public IReadOnlyList<PackageSource> SourceList { get; set; } = [Public];
        public Func<PackageSource, CancellationToken, Task<PackageFeedAnswer>>? SearchFeed { get; init; }
        public Func<PackageSource, CancellationToken, Task<IReadOnlyList<string>>>? Versions { get; init; }
        public PackageFeedSourceList Listed { get; init; } = PackageFeedSourceList.Empty;
        public PackageFeedConfigChain Config { get; init; } = PackageFeedConfigChain.Empty;
        public Func<PackageFeedChange, string?, Task<PackageProcessResult>>? Change { get; set; }
        public PackageSettings Settings { get; init; } = new();
        public PackageSettings? Saved { get; private set; }
        public List<(PackageSource Source, string Directory)> Searched { get; } = [];
        public List<(PackageFeedChange Change, string? Password)> Changes { get; } = [];
        public int ListCount, SourceReads;

        public Task<PackageInventory> ReadProjectAsync(string projectPath, CancellationToken cancellationToken)
        {
            SourceReads++;
            return Task.FromResult(new PackageInventory([new("Example", "1.0.0", "1.0.0", "net10.0")], SourceList, [], null, null));
        }

        public Task<IReadOnlyList<PackageSource>> ReadSourcesAsync(string directory, CancellationToken cancellationToken)
        {
            SourceReads++;
            return Task.FromResult(SourceList);
        }

        public Task<IReadOnlyList<PackageSearchItem>> SearchAsync(PackageSource source, string query, bool prerelease, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<PackageSearchItem>>([]);
        public Task<IReadOnlyList<string>> GetVersionsAsync(PackageSource source, string packageId, bool prerelease, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<PackageProcessResult> ChangeAsync(string projectPath, string packageId, string? version, bool remove, IProgress<string>? output, CancellationToken cancellationToken) => Task.FromResult(new PackageProcessResult(0, ""));
        public Task<PackageSettings> LoadSettingsAsync() => Task.FromResult(Settings);

        public Task SaveSettingsAsync(PackageSettings settings)
        {
            Saved = settings;
            return Task.CompletedTask;
        }

        public Task<PackageFeedAnswer> SearchFeedAsync(PackageSource source, string directory, string query, bool prerelease, CancellationToken cancellationToken)
        {
            Searched.Add((source, directory));
            return SearchFeed?.Invoke(source, cancellationToken) ?? Task.FromResult(new PackageFeedAnswer([], null));
        }

        public Task<IReadOnlyList<string>> GetFeedVersionsAsync(PackageSource source, string directory, string packageId, bool prerelease, CancellationToken cancellationToken) =>
            Versions?.Invoke(source, cancellationToken) ?? Task.FromResult<IReadOnlyList<string>>([]);

        public Task<PackageFeedSourceList> ListFeedSourcesAsync(string directory, string? solutionDirectory, CancellationToken cancellationToken)
        {
            ListCount++;
            return Task.FromResult(Listed);
        }

        public Task<PackageFeedConfigChain> ReadFeedConfigAsync(string directory, CancellationToken cancellationToken) => Task.FromResult(Config);

        public Task<PackageProcessResult> ChangeFeedSourceAsync(string directory, PackageFeedChange change, string? password, IProgress<string>? output, CancellationToken cancellationToken)
        {
            Changes.Add((change, password));
            return Change?.Invoke(change, password) ?? Task.FromResult(new PackageProcessResult(0, "Package source with Name: " + change.Name + " changed successfully."));
        }
    }
}
