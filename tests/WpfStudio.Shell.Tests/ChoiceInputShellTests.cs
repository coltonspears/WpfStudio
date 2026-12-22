using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Options;
using WpfStudio.App.Features.Packages;
using WpfStudio.App.Features.Performance;
using WpfStudio.App.Features.Profiling;
using WpfStudio.App.Features.XamlRefactoring;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Profiling;
using WpfStudio.Core;
using WpfStudio.Core.ChoiceInputs;
using Kinds = WpfStudio.Contracts.XamlRefactoringKinds;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The second pass of pickers and checks, through the view models that use them: an invalid value is said beside its box
/// and holds the confirming command, and a valid one reaches the code that used the text before exactly as typed.
/// </summary>
public sealed class ChoiceInputShellTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wpfstudio-choice-shell-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static async Task WaitForAsync(Func<bool> condition, string what)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        while (!condition())
        {
            try
            {
                await Task.Delay(20, timeout.Token);
            }
            catch (OperationCanceledException)
            {
                Assert.Fail("Timed out waiting for " + what);
            }
        }
    }

    // ------------------------------------------------------------------ Packages

    private string Project
    {
        get
        {
            var path = Path.Combine(_folder, "Example.csproj");
            if (!File.Exists(path)) File.WriteAllText(path, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
            return path;
        }
    }

    private PackagesViewModel Packages(PackageService service)
    {
        var vm = new PackagesViewModel(service, new FakeDialogs(), () => Task.FromResult(true), () => Task.CompletedTask);
        vm.SetWorkspace(new(Project, "10.0.400", [new("id", "Example", Project, "net10.0", null, false, [])], []));
        return vm;
    }

    [Fact]
    public async Task APackageIdOrVersionTheCommandWouldRefuseHoldsInstallAndSaysWhy()
    {
        var service = new PackageService();
        using var vm = Packages(service);
        vm.PackageId = "Example";
        vm.SelectedVersion = "1.0.0";
        Assert.True(vm.InstallCommand.CanExecute(null));
        Assert.Null(vm.PackageIdProblem);
        Assert.Null(vm.VersionProblem);

        vm.PackageId = "Example Package";
        Assert.Contains("no spaces", vm.PackageIdProblem, StringComparison.Ordinal);
        Assert.False(vm.InstallCommand.CanExecute(null));
        vm.PackageId = "Example";
        vm.SelectedVersion = "1.*";
        Assert.Contains("floating", vm.VersionProblem, StringComparison.Ordinal);
        Assert.False(vm.InstallCommand.CanExecute(null));
        vm.SelectedVersion = "[1.0,2.0)";
        Assert.Contains("range", vm.VersionProblem, StringComparison.Ordinal);
        Assert.False(vm.InstallCommand.CanExecute(null));

        // A version typed with spaces around it is installed as before: trimmed, otherwise unchanged.
        vm.SelectedVersion = " 2.0.0-beta.1 ";
        Assert.Null(vm.VersionProblem);
        Assert.True(vm.InstallCommand.CanExecute(null));
        await vm.InstallCommand.ExecuteAsync(null);
        Assert.Equal(("Example", (string?)"2.0.0-beta.1"), Assert.Single(service.Changes));
    }

    [Fact]
    public void AVersionTheLoadedListDoesNotHoldIsAWarningThatDoesNotHoldInstall()
    {
        using var vm = Packages(new PackageService());
        vm.PackageId = "Example";
        vm.SelectedVersion = "3.0.0";
        Assert.Null(vm.VersionNote);
        vm.Versions.Add("2.0.0");
        Assert.Contains("does not list 3.0.0", vm.VersionNote, StringComparison.Ordinal);
        Assert.True(vm.InstallCommand.CanExecute(null));
        vm.Versions.Add("1.0.0");
        Assert.NotNull(vm.VersionNote);
        vm.Versions.Add("3.0.0");
        Assert.Null(vm.VersionNote);
        vm.SelectedVersion = "4.0.0";
        Assert.NotNull(vm.VersionNote);
        vm.Versions.Clear();
        Assert.Null(vm.VersionNote);
    }

    [Theory]
    [InlineData("1.0.0")]
    [InlineData("1.0")]
    [InlineData("1.2.3.4")]
    [InlineData("9.0.0-preview.1")]
    [InlineData("1.0.0+meta")]
    [InlineData("1")]
    [InlineData("1.*")]
    [InlineData("[1.0,2.0)")]
    [InlineData("v1.0")]
    [InlineData("1.0.0-")]
    public void TheBoxAcceptsExactlyTheVersionsTheCommandIsGiven(string version)
    {
        bool commandTakes;
        try
        {
            NuGetPackageService.CreateChangeArguments(Project, "Example", version, remove: false);
            commandTakes = true;
        }
        catch (ArgumentException)
        {
            commandTakes = false;
        }
        Assert.Equal(commandTakes, ChoiceInputPackages.VersionProblem(version) is null);
    }

    [Theory]
    [InlineData("Example")]
    [InlineData("a")]
    [InlineData("Example Package")]
    [InlineData("-Example")]
    [InlineData("Ex/ample")]
    public void TheBoxAcceptsExactlyThePackageIdsTheCommandIsGiven(string id)
    {
        bool commandTakes;
        try
        {
            NuGetPackageService.CreateChangeArguments(Project, id, "1.0.0", remove: false);
            commandTakes = true;
        }
        catch (ArgumentException)
        {
            commandTakes = false;
        }
        Assert.Equal(commandTakes, ChoiceInputPackages.IdProblem(id) is null);
    }

    [Fact]
    public async Task ProvidersTheRecorderCannotReadStopRecordingButNotOpeningATrace()
    {
        var data = Directory.CreateTempSubdirectory("WpfStudio-ChoiceInput-").FullName;
        try
        {
            await using var model = new PerformanceProfilerViewModel(new FakeTraceProfiler(), new DumpFiles(), new FakeDesktop(), new InlineDispatcher(), new WeakReferenceMessenger(), Options.Create(new StudioPaths { DataDirectory = data }));
            model.SelectedProcess = new ProfileProcess(42, "Demo", 0, 0, "");
            Assert.True(model.StartCommand.CanExecute(null));
            Assert.True(model.LaunchCommand.CanExecute(null));

            model.ExtraProviders = "MyCompany-Orders:0xF:9";
            Assert.Contains("is not a level", model.ProvidersProblem, StringComparison.Ordinal);
            Assert.False(model.StartCommand.CanExecute(null));
            Assert.False(model.LaunchCommand.CanExecute(null));
            Assert.True(model.OpenTraceCommand.CanExecute(null));

            // What was accepted before still is, written either way.
            model.ExtraProviders = "MyCompany-MyApp, Microsoft-Extensions-Logging:4:4";
            Assert.Null(model.ProvidersProblem);
            Assert.True(model.StartCommand.CanExecute(null));
            Assert.True(model.LaunchCommand.CanExecute(null));
        }
        finally
        {
            Directory.Delete(data, true);
        }
    }

    private sealed class PackageService : INuGetPackageService
    {
        public List<(string Id, string? Version)> Changes { get; } = [];

        public Task<PackageInventory> ReadProjectAsync(string projectPath, CancellationToken cancellationToken) =>
            Task.FromResult(new PackageInventory([new("Example", "1.0.0", "1.0.0", "net10.0")], [new("nuget.org", "https://api.nuget.org/v3/index.json")], [], null, null));

        public Task<IReadOnlyList<PackageSearchItem>> SearchAsync(PackageSource source, string query, bool prerelease, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<PackageSearchItem>>([]);
        public Task<IReadOnlyList<string>> GetVersionsAsync(PackageSource source, string packageId, bool prerelease, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>(["1.0.0"]);

        public Task<PackageProcessResult> ChangeAsync(string projectPath, string packageId, string? version, bool remove, IProgress<string>? output, CancellationToken cancellationToken)
        {
            Changes.Add((packageId, version));
            return Task.FromResult(new PackageProcessResult(0, "OK"));
        }
    }

    // ------------------------------------------------------------------ Memory profiler DAC

    [Fact]
    public async Task ADacThatIsNotThereHoldsOpeningUntilItIsFixedOrEmptiedAndAGoodOneIsPassedOn()
    {
        var dac = Path.Combine(_folder, "mscordaccore.dll");
        File.WriteAllText(dac, "");
        var profiler = new RecordingProfiler();
        await using var model = new MemoryProfilerViewModel(profiler, new DumpFiles(), new FakeDesktop(), new ProcessMemorySampler());
        Assert.True(model.OpenDumpCommand.CanExecute(null));

        model.DacPath = Path.Combine(_folder, "missing.dll");
        await WaitForAsync(() => model.DacProblem is not null, "the missing DAC to be marked");
        Assert.Contains("no file at this path", model.DacProblem, StringComparison.Ordinal);
        Assert.False(model.OpenDumpCommand.CanExecute(null));
        Assert.Contains("wait for the DAC", model.Status, StringComparison.Ordinal);

        model.DacPath = "";
        await WaitForAsync(() => model.DacProblem is null, "the emptied DAC box to be accepted");
        Assert.True(model.OpenDumpCommand.CanExecute(null));

        model.DacPath = _folder;
        await WaitForAsync(() => model.DacProblem is not null, "a folder to be marked");
        Assert.Contains("This is a folder", model.DacProblem, StringComparison.Ordinal);
        model.DacPath = dac;
        await WaitForAsync(() => model.DacProblem is null, "the DAC to be accepted");
        Assert.Null(model.DacNote);
        Assert.True(model.OpenDumpCommand.CanExecute(null));

        await model.OpenDumpCommand.ExecuteAsync(null);
        Assert.Equal(dac, profiler.LastCapture?.DacPath);
    }

    [Fact]
    public async Task AFileNotNamedLikeADacIsOnlyAWarning()
    {
        var other = Path.Combine(_folder, "coreclr.dll");
        File.WriteAllText(other, "");
        await using var model = new MemoryProfilerViewModel(new RecordingProfiler(), new DumpFiles(), new FakeDesktop(), new ProcessMemorySampler());
        model.DacPath = Path.Combine(_folder, "missing.dll");
        await WaitForAsync(() => model.DacProblem is not null, "the missing DAC to be marked");
        model.DacPath = other;
        await WaitForAsync(() => model.DacProblem is null, "the file to be accepted");
        Assert.Contains("named mscordaccore", model.DacNote, StringComparison.Ordinal);
        Assert.True(model.OpenDumpCommand.CanExecute(null));
    }

    private sealed class RecordingProfiler : IMemoryProfiler
    {
        public HeapCaptureRequest? LastCapture { get; private set; }

        public Task<IMemorySession> OpenAsync(HeapCaptureRequest request, CancellationToken cancellationToken = default)
        {
            LastCapture = request;
            return Task.FromException<IMemorySession>(new InvalidOperationException("The test reads only the request."));
        }

        public Task<IReadOnlyList<ProfileProcess>> GetProcessesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ProfileProcess>>([]);
    }

    private sealed class DumpFiles : IFileDialogService
    {
        public Task<string?> OpenFileAsync(string title, string filter, string? initialDirectory = null) => Task.FromResult<string?>("fixture.dmp");
        public Task<string?> SaveFileAsync(string title, string filter, string? suggestedFileName = null) => Task.FromResult<string?>(null);
        public Task<string?> OpenFolderAsync(string title, string? initialDirectory = null) => Task.FromResult<string?>(null);
    }

    // ------------------------------------------------------------------ Wrap in

    private static readonly XamlRefactoringRequest Request = new(new XamlCompletionRequest(@"C:\App\View.xaml", "<Grid />", 0, 3));

    [Fact]
    public void AContainerThatIsNotAnElementNameIsNamedAndHoldsApply()
    {
        var form = new XamlRefactoringFormViewModel(_ => Task.FromResult<string?>(null));
        form.Open(null!, Request, new(Kinds.Wrap, "Wrap in…", new XamlRefactoringForm(Choices: ["Grid", "Border"])));
        Assert.Null(form.ContainerProblem);
        Assert.True(form.CanApply);

        form.Container = "<Border>";
        Assert.Contains("without < and >", form.ContainerProblem, StringComparison.Ordinal);
        Assert.False(form.CanApply);
        Assert.False(form.ApplyCommand.CanExecute(null));
        form.Container = "Grid.Row";
        Assert.Contains("names a property", form.ContainerProblem, StringComparison.Ordinal);
        Assert.False(form.CanApply);

        form.Container = " local:Card ";
        Assert.Null(form.ContainerProblem);
        Assert.True(form.ApplyCommand.CanExecute(null));
        Assert.Equal(new XamlRefactoringChoices(Container: "local:Card"), form.Choices());

        // Other kinds of form have no container to check.
        form.Open(null!, Request, new(Kinds.BindingOptions, "Binding options…", new XamlRefactoringForm(Mode: "TwoWay")));
        Assert.Null(form.ContainerProblem);
    }
}
