using WpfStudio.App.Features.Snapshots;
using WpfStudio.Contracts;
using WpfStudio.Core.Imaging.SnapshotCompare;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Approve snapshot, Compare with snapshot and Compare all against a renderer that draws a fixed picture, so the
/// snapshot files, the index and the statuses can be checked without a preview process.
/// </summary>
public sealed class ViewSnapshotTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ViewSnapshotTests-" + Guid.NewGuid().ToString("N"));
    private readonly List<ViewSnapshotsViewModel> _models = [];
    private string Project => Path.Combine(_root, "App");

    public ViewSnapshotTests() => Directory.CreateDirectory(Path.Combine(Project, "Views"));
    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        // A comparison that ends selects its first result, which reads the approved picture in the background. The folder is
        // deleted once every model has read its pictures: a read still under way holds the file open, and Windows refuses the delete.
        var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(1);
        foreach (var model in _models)
            while (model.IsLoadingPictures && DateTime.UtcNow < deadline) await Task.Delay(10);
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [Fact]
    public async Task ApprovingFromTheDesignerWritesThePictureAndTheIndex()
    {
        var (model, host, renderer) = Create();
        var source = await ViewAsync("Views/MainView.xaml");

        string status = await model.ApproveFromDesignerAsync(source);

        Assert.StartsWith("Approved MainView.xaml · Default", status, StringComparison.Ordinal);
        var store = model.Service.StoreFor(source.Project);
        Assert.Equal(Path.Combine(Project, "Snapshots"), store.Folder);
        var entry = Assert.Single((await store.LoadAsync()).Entries);
        Assert.Equal("Views/MainView.xaml", entry.View);
        Assert.Equal(SnapshotSettings.DefaultScenario, entry.Settings.Scenario);
        Assert.Equal(renderer.Png, await store.ReadAsync(entry));
        Assert.Empty(host.Confirmations);
        Assert.Equal(1, renderer.Renders);
    }

    [Fact]
    public async Task ComparingAnUnchangedViewTwiceKeepsTheApprovedSnapshotAsItIs()
    {
        var (model, _, _) = Create();
        var source = await ViewAsync("Views/MainView.xaml");
        await model.ApproveFromDesignerAsync(source);
        string index = Path.Combine(Project, "Snapshots", SnapshotIndex.FileName);
        byte[] before = await File.ReadAllBytesAsync(index);

        for (int run = 0; run < 2; run++)
        {
            await model.CompareFromDesignerAsync(source);
            Assert.Equal(SnapshotStatus.Unchanged, Assert.Single(model.Items).Status);
        }
        Assert.Contains("already matches", await model.ApproveFromDesignerAsync(source), StringComparison.Ordinal);
        Assert.Equal(before, await File.ReadAllBytesAsync(index));
        Assert.True(model.IsOpen);
    }

    [Fact]
    public async Task AChangedColourIsReportedWithItsRegionAndCanBeApprovedAsTheNewLook()
    {
        var (model, _, renderer) = Create();
        var source = await ViewAsync("Views/MainView.xaml");
        await model.ApproveFromDesignerAsync(source);
        renderer.Picture = Picture(square: (0, 0, 200));

        await model.CompareFromDesignerAsync(source);

        var item = Assert.Single(model.Items);
        Assert.Equal(SnapshotStatus.Changed, item.Status);
        var region = Assert.Single(item.Check.Outcome.Comparison!.Regions);
        Assert.True(region.X <= 20 && region.Y <= 10 && region.Right >= 30 && region.Bottom >= 20, $"Region {region} does not cover the square.");
        Assert.Same(item, model.SelectedItem);
        Assert.True(model.ApproveSelectedCommand.CanExecute(null));

        await model.ApproveSelectedCommand.ExecuteAsync(null);

        Assert.Equal(SnapshotStatus.Unchanged, item.Status);
        Assert.False(model.ApproveSelectedCommand.CanExecute(null));
        await model.CompareFromDesignerAsync(source);
        Assert.Equal(SnapshotStatus.Unchanged, Assert.Single(model.Items).Status);
    }

    [Fact]
    public async Task DecliningToReplaceKeepsTheApprovedPicture()
    {
        var (model, host, renderer) = Create();
        var source = await ViewAsync("Views/MainView.xaml");
        await model.ApproveFromDesignerAsync(source);
        var store = model.Service.StoreFor(source.Project);
        byte[] approved = (await store.ReadAsync(Assert.Single((await store.LoadAsync()).Entries)))!;
        renderer.Picture = Picture(square: (0, 0, 200));
        host.Confirm = false;

        string status = await model.ApproveFromDesignerAsync(source);

        Assert.Equal("Approval cancelled. The approved snapshot is unchanged.", status);
        Assert.Equal("Replace the approved snapshot?", Assert.Single(host.Confirmations));
        Assert.Equal(approved, await store.ReadAsync(Assert.Single((await store.LoadAsync()).Entries)));
    }

    [Fact]
    public async Task ComparingAViewWithNoApprovedSnapshotSaysSoWithoutOpeningTheOverlay()
    {
        var (model, _, _) = Create();
        string status = await model.CompareFromDesignerAsync(await ViewAsync("Views/MainView.xaml"));
        Assert.Contains("has no approved snapshot yet", status, StringComparison.Ordinal);
        Assert.False(model.IsOpen);
        Assert.Empty(model.Items);
    }

    [Fact]
    public async Task ARenderThatFailsIsNeverApproved()
    {
        var (model, _, renderer) = Create();
        renderer.Error = "Line 1: unknown element.";
        var source = await ViewAsync("Views/MainView.xaml");

        string status = await model.ApproveFromDesignerAsync(source);

        Assert.Contains("could not be approved: Line 1: unknown element.", status, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(Project, "Snapshots", SnapshotIndex.FileName)));
    }

    [Fact]
    public async Task CompareAllReportsUnchangedChangedNewAndMissing()
    {
        var (model, host, renderer) = Create();
        var main = await ViewAsync("Views/MainView.xaml");
        var settings = await ViewAsync("Views/SettingsView.xaml");
        var gone = await ViewAsync("Views/GoneView.xaml");
        foreach (var source in new[] { main, settings, gone }) await model.ApproveFromDesignerAsync(source);
        File.Delete(gone.ViewPath);
        // A scenario declared for the main view after it was approved: rendered and listed as new.
        await File.WriteAllTextAsync(Path.Combine(Project, "wpfstudio.preview.json"),
            """{ "version": 1, "views": [ { "path": "Views/MainView.xaml", "scenarios": [ { "name": "Empty", "dataContextFactory": { "typeName": "App.Samples", "methodName": "Empty" } } ] } ] }""");
        // The settings view is open in an editor with a change: the editor's text is what gets compared.
        host.OpenTexts[settings.ViewPath] = settings.Text.Replace("Gray", "Red", StringComparison.Ordinal);
        renderer.Draw = request => request.Text.Contains("Red", StringComparison.Ordinal) ? Picture(square: (0, 0, 200)) : Picture();

        await model.CompareAllAsync();

        Assert.False(model.IsRunning);
        Assert.True(model.IsOpen);
        var results = model.Items.ToDictionary(item => item.View + " · " + item.Scenario, item => item.Status);
        Assert.Equal(SnapshotStatus.Unchanged, results["Views/MainView.xaml · Default"]);
        Assert.Equal(SnapshotStatus.Changed, results["Views/SettingsView.xaml · Default"]);
        Assert.Equal(SnapshotStatus.Missing, results["Views/GoneView.xaml · Default"]);
        Assert.Equal(4, model.Items.Count);
        Assert.Equal(4, model.Planned);
        Assert.Equal(4, model.Completed);
        // Changed first, unchanged last.
        Assert.Equal(SnapshotStatus.Changed, model.Items[0].Status);
        Assert.Equal(SnapshotStatus.Unchanged, model.Items[^1].Status);
        Assert.Equal("4 compared: 1 changed, 1 new, 1 missing, 0 failed.", model.Subtitle);
        Assert.Equal(model.Subtitle, host.Statuses[^1]);
    }

    [Fact]
    public async Task CompareAllUsesTheSettingsTheSnapshotWasApprovedWith()
    {
        var (model, _, renderer) = Create();
        var source = await ViewAsync("Views/MainView.xaml");
        source = source with { Settings = source.Settings with { Width = 320, Height = 200 } };
        await model.ApproveFromDesignerAsync(source);
        var requests = new List<PreviewRequest>();
        renderer.Draw = request =>
        {
            lock (requests) requests.Add(request);
            return Picture();
        };

        await model.CompareAllAsync();

        var request = Assert.Single(requests);
        Assert.Equal(320, request.Width);
        Assert.Equal(200, request.Height);
        Assert.Equal(source.ViewPath, request.Path);
    }

    [Fact]
    public async Task CancellingCompareAllStopsItAndSaysHowFarItGot()
    {
        var (model, _, renderer) = Create();
        for (int view = 0; view < 3; view++) await model.ApproveFromDesignerAsync(await ViewAsync($"Views/View{view}.xaml"));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        renderer.Wait = async token =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        };

        var run = model.CompareAllAsync();
        await started.Task.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.True(model.CancelCommand.CanExecute(null));
        model.CancelCommand.Execute(null);
        await run.WaitAsync(TimeSpan.FromMinutes(1));

        Assert.False(model.IsRunning);
        Assert.StartsWith("Cancelled after 0 of 3.", model.Subtitle, StringComparison.Ordinal);

        // A cancelled run does not stand in the way of the next one.
        renderer.Wait = null;
        await model.CompareAllAsync();
        Assert.False(model.IsRunning);
        Assert.Equal(3, model.Items.Count);
        Assert.All(model.Items, item => Assert.Equal(SnapshotStatus.Unchanged, item.Status));
        Assert.Equal("3 compared: 0 changed, 0 new, 0 missing, 0 failed.", model.Subtitle);
    }

    [Fact]
    public async Task CompareAllListsItsResultsEndsAndCanRunAgainWithApprovalsAfterIt()
    {
        var (model, _, renderer) = Create();
        var source = await ViewAsync("Views/MainView.xaml");
        await model.ApproveFromDesignerAsync(source);

        await model.CompareAllAsync();

        Assert.False(model.IsRunning);
        Assert.True(model.CompareAllCommand.CanExecute(null));
        Assert.Equal(SnapshotStatus.Unchanged, Assert.Single(model.Items).Status);
        Assert.Equal(1, model.Planned);
        Assert.Equal(1, model.Completed);
        Assert.Equal("", model.ProgressText);
        Assert.Equal("1 compared: 0 changed, 0 new, 0 missing, 0 failed.", model.Subtitle);

        renderer.Picture = Picture(square: (0, 0, 200));
        await model.CompareAllAsync();

        Assert.False(model.IsRunning);
        var item = Assert.Single(model.Items);
        Assert.Equal(SnapshotStatus.Changed, item.Status);
        Assert.Same(item, model.SelectedItem);
        Assert.Equal("1 compared: 1 changed, 0 new, 0 missing, 0 failed.", model.Subtitle);
        await model.ApproveSelectedCommand.ExecuteAsync(null);
        Assert.Equal(SnapshotStatus.Unchanged, item.Status);
        Assert.Contains("already matches", await model.ApproveFromDesignerAsync(source), StringComparison.Ordinal);
        Assert.Equal(SnapshotStatus.Unchanged, (await CompareFromDesignerAsync(model, source)).Status);
    }

    [Fact]
    public async Task ADamagedIndexIsReportedAsAFailureAndNotOverwritten()
    {
        var (model, _, _) = Create();
        string index = Path.Combine(Project, "Snapshots", SnapshotIndex.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(index)!);
        await File.WriteAllTextAsync(index, "{ not json");

        await model.CompareAllAsync();

        Assert.Equal(SnapshotStatus.Failed, Assert.Single(model.Items).Status);
        Assert.Contains("cannot be read", model.Items[0].Message, StringComparison.Ordinal);
        Assert.Contains("could not be approved", await model.ApproveFromDesignerAsync(await ViewAsync("Views/MainView.xaml")), StringComparison.Ordinal);
        Assert.Equal("{ not json", await File.ReadAllTextAsync(index));
    }

    [Fact]
    public async Task SnapshotsKeptOnThisComputerGoToTheDataFolder()
    {
        var (model, host, _) = Create();
        model.Location = SnapshotLocation.DataFolder;
        var source = await ViewAsync("Views/MainView.xaml");

        await model.ApproveFromDesignerAsync(source);

        Assert.False(Directory.Exists(Path.Combine(Project, "Snapshots")));
        Assert.StartsWith(Path.Combine(host.DataDirectory, "view-snapshots"), model.Service.StoreFor(source.Project).Folder, StringComparison.Ordinal);
        Assert.Equal(SnapshotLocation.DataFolder, host.SavedLocation);
    }

    [Fact]
    public async Task TheShellAsksForASolutionBeforeComparingAll()
    {
        await using var test = new ShellTestContext();
        await test.Shell.CompareAllViewSnapshotsCommand.ExecuteAsync(null);
        Assert.Equal("Open a solution to compare its view snapshots", test.Shell.Status);
        Assert.False(test.Shell.ViewSnapshots.IsOpen);
    }

    [Fact]
    public async Task TheOverlayKeepsTheDesignersNativePreviewHiddenWhileItIsOpen()
    {
        await using var test = new ShellTestContext();
        var shell = test.Shell;
        shell.ViewSnapshots.IsOpen = true;
        Assert.True(shell.Designer.IsOverlayOpen);
        // Another overlay closing must not bring the native preview back over this one.
        shell.IsScaffoldOpen = true;
        shell.IsScaffoldOpen = false;
        Assert.True(shell.Designer.IsOverlayOpen);
        shell.ViewSnapshots.CloseCommand.Execute(null);
        Assert.False(shell.Designer.IsOverlayOpen);
    }

    private static async Task<ViewSnapshotItem> CompareFromDesignerAsync(ViewSnapshotsViewModel model, ViewSnapshotSource source)
    {
        await model.CompareFromDesignerAsync(source);
        Assert.False(model.IsRunning);
        return Assert.Single(model.Items);
    }

    private (ViewSnapshotsViewModel Model, FakeHost Host, FakeRenderer Renderer) Create()
    {
        var renderer = new FakeRenderer();
        var host = new FakeHost(_root, Project);
        // One render at a time: InlineDispatcher runs each report on the worker that posts it.
        var model = new ViewSnapshotsViewModel(host, new InlineDispatcher(), () => renderer);
        model.Service.MaxConcurrentRenders = 1;
        _models.Add(model);
        return (model, host, renderer);
    }

    private async Task<ViewSnapshotSource> ViewAsync(string relative)
    {
        string path = Path.Combine(Project, relative.Replace('/', Path.DirectorySeparatorChar));
        string text = """<Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Background="Gray" />""";
        await File.WriteAllTextAsync(path, text);
        return new(path, text, new ViewSnapshotProject(Project), new SnapshotSettings(SnapshotSettings.DefaultScenario, 64, 48), null);
    }

    /// <summary>A white 64 × 48 picture with a 10 × 10 square at (20, 10), grey unless given another colour (blue, green, red).</summary>
    private static SnapshotImage Picture((byte Blue, byte Green, byte Red)? square = null)
    {
        var image = SnapshotImage.Filled(64, 48, 255, 255, 255);
        var (blue, green, red) = square ?? ((byte)128, (byte)128, (byte)128);
        for (int y = 10; y < 20; y++)
            for (int x = 20; x < 30; x++)
            {
                int offset = y * image.Stride + x * 4;
                image.Pixels[offset] = blue;
                image.Pixels[offset + 1] = green;
                image.Pixels[offset + 2] = red;
                image.Pixels[offset + 3] = 255;
            }
        return image;
    }

    private sealed class FakeRenderer : IViewSnapshotRenderer
    {
        private int _renders;

        public SnapshotImage Picture
        {
            set => Draw = _ => value;
        }

        public Func<PreviewRequest, SnapshotImage> Draw { get; set; } = _ => ViewSnapshotTests.Picture();
        public Func<CancellationToken, Task>? Wait { get; set; }
        public string? Error { get; set; }
        public int Renders => _renders;
        public byte[] Png => SnapshotPng.Encode(Draw(null!));

        public async Task<ViewSnapshotRender> RenderAsync(PreviewRequest request, CancellationToken token)
        {
            Interlocked.Increment(ref _renders);
            if (Wait is { } wait) await wait(token);
            return Error is { } error ? new(null, error) : new(SnapshotPng.Encode(Draw(request)));
        }

        // Shared by every caller in these tests, so disposing changes nothing.
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeHost(string root, string project) : IViewSnapshotHost
    {
        public bool Confirm { get; set; } = true;
        public List<string> Confirmations { get; } = [];
        public List<string> Statuses { get; } = [];
        public Dictionary<string, string> OpenTexts { get; } = new(StringComparer.OrdinalIgnoreCase);
        public SnapshotLocation? SavedLocation { get; private set; }

        public string? WorkspacePath => Path.Combine(root, "App.sln");
        public string? SolutionDirectory => root;
        public string DataDirectory => Path.Combine(root, "data");
        public IReadOnlyList<string>? SymbolDirectories => null;
        public CancellationToken Lifetime => CancellationToken.None;
        public IReadOnlyList<ViewSnapshotProject> SnapshotProjects() => [new(project)];
        public IReadOnlyDictionary<string, string> OpenXamlTexts() => new Dictionary<string, string>(OpenTexts, StringComparer.OrdinalIgnoreCase);

        public Task<bool> ConfirmAsync(string title, string message)
        {
            Confirmations.Add(title);
            return Task.FromResult(Confirm);
        }

        public Task OpenViewAsync(string path) => Task.CompletedTask;
        public void RevealFolder(string path) { }
        public void ReportStatus(string status) => Statuses.Add(status);
        public void SnapshotOverlayChanged(bool isOpen) { }
        public Task<SnapshotLocation> LoadSnapshotLocationAsync(string workspacePath, CancellationToken token) => Task.FromResult(SavedLocation ?? SnapshotLocation.ProjectFolder);

        public Task SaveSnapshotLocationAsync(string workspacePath, SnapshotLocation location, CancellationToken token)
        {
            SavedLocation = location;
            return Task.CompletedTask;
        }
    }
}
