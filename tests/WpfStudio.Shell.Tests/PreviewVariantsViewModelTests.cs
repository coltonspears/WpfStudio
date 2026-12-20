using System.Windows.Media.Imaging;
using WpfStudio.App.Features.PreviewVariants;
using WpfStudio.App.Features.Snapshots;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Imaging.SnapshotCompare;
using WpfStudio.Core.Wpf.PreviewVariants;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// WPF › Preview variants… against a preview client that draws a small picture per request, so the order of the tiles,
/// a tile that fails, Cancel and Render again can be checked without a preview process.
/// </summary>
public sealed class PreviewVariantsViewModelTests : IDisposable
{
    private const string View = """<UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock Text="Hello" /></UserControl>""";
    private const string Dark = """<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><SolidColorBrush x:Key="Accent" Color="Black" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" /></ResourceDictionary>""";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-PreviewVariantTests-" + Guid.NewGuid().ToString("N"));
    private string Project => Path.Combine(_root, "App");
    private string DarkPath => Path.Combine(Project, "Themes", "Dark.xaml");

    public PreviewVariantsViewModelTests()
    {
        Directory.CreateDirectory(Path.Combine(Project, "Themes"));
        File.WriteAllText(DarkPath, Dark);
        File.WriteAllText(Path.Combine(Project, "Strings.fr.resx"), "<root />");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [Fact]
    public async Task OpeningFindsTheProjectsCulturesAndThemesAndRendersNothing()
    {
        var (model, host, preview, _) = Create();

        await model.OpenAsync();

        Assert.True(model.IsOpen);
        Assert.Equal([true], host.OverlayChanges);
        Assert.Equal("MainView.xaml · 1 culture and 1 theme found in the project", model.Subtitle);
        Assert.Equal(["fr", "en-US", "de-DE", "ar-SA", "ja-JP"], model.Axes.Single(axis => axis.Dimension == PreviewVariantDimension.Culture).Values.Select(value => value.Key));
        Assert.Equal("4 tiles across", model.PlanText);
        Assert.True(model.RenderCommand.CanExecute(null));
        Assert.Empty(model.Tiles);
        Assert.Empty(preview.Requests);
    }

    [Fact]
    public async Task TilesRenderOneAfterAnotherAcrossThenDown()
    {
        var (model, host, preview, _) = Create();
        // The dictionary is open in an editor: its text there is what the tiles use.
        string edited = Dark.Replace("Black", "#FF202020", StringComparison.Ordinal);
        host.OpenTexts[Path.GetFullPath(DarkPath)] = edited;
        await model.OpenAsync();
        model.Down = PreviewVariantDimension.Theme;
        Assert.Equal("8 tiles: 4 across, 2 down", model.PlanText);

        await model.RenderCommand.ExecuteAsync(null);

        Assert.Equal(1, preview.MostAtOnce);
        Assert.Equal(["fr", "en-US", "de-DE", "ar-SA", "fr", "en-US", "de-DE", "ar-SA"], preview.Requests.Select(request => request.Variant!.Culture));
        Assert.Equal<string?>([null, null, null, null, DarkPath, DarkPath, DarkPath, DarkPath], preview.Requests.Select(request => request.Variant!.ThemePath));
        Assert.All(preview.Requests.Skip(4), request => Assert.Equal(edited, request.Variant!.ThemeText));
        Assert.All(preview.Requests, request =>
        {
            Assert.Equal(PreviewMode.Source, request.Mode);
            Assert.Null(request.Scenario);
            Assert.True(request.SizeToRoot);
            Assert.Equal(View, request.Text);
        });
        Assert.Equal(preview.Requests.Select(request => request.Version).Order(), preview.Requests.Select(request => request.Version));
        Assert.Equal(["fr · As the app", "en-US · As the app", "de-DE · As the app", "ar-SA · As the app", "fr · Dark", "en-US · Dark", "de-DE · Dark", "ar-SA · Dark"],
            model.Tiles.Select(tile => tile.Caption));
        Assert.All(model.Tiles, tile =>
        {
            Assert.Equal(PreviewVariantTileState.Done, tile.State);
            Assert.NotNull(tile.Image);
        });
        Assert.Equal(4, model.Columns);
        Assert.Equal("Rendered 8 tiles.", model.Message);
        Assert.False(model.IsRunning);
        Assert.False(model.IsStale);
        Assert.Equal("Render again", model.RenderLabel);
    }

    [Fact]
    public async Task AScaleIsRenderedAsMorePixels()
    {
        var (model, _, preview, _) = Create();
        await model.OpenAsync();
        model.Across = PreviewVariantDimension.Scale;

        await model.RenderCommand.ExecuteAsync(null);

        Assert.Equal([1, 1.5, 2], preview.Requests.Select(request => request.Variant!.Scale));
        Assert.Equal([(8, 6), (12, 9), (16, 12)], model.Tiles.Select(tile => (tile.PixelWidth, tile.PixelHeight)));
        Assert.Equal(["en-US · 100%", "en-US · 150%", "en-US · 200%"], model.Tiles.Select(tile => tile.Caption));
    }

    [Fact]
    public async Task ATileThatFailsShowsWhyAndTheOthersStillRender()
    {
        var (model, _, preview, _) = Create();
        preview.Render = (request, _) => request.Variant!.Culture switch
        {
            "en-US" => Task.FromException<PreviewSnapshot>(new TimeoutException("The preview took longer than 30 seconds.")),
            "de-DE" => Task.FromResult(new PreviewSnapshot(request.Version, false, null, 0, 0, [], [], "Windows does not know the culture.")),
            _ => Task.FromResult(FakeVariantPreview.Picture(request)),
        };
        await model.OpenAsync();

        await model.RenderCommand.ExecuteAsync(null);

        Assert.Equal(4, preview.Requests.Count);
        Assert.Equal([PreviewVariantTileState.Done, PreviewVariantTileState.Failed, PreviewVariantTileState.Failed, PreviewVariantTileState.Done], model.Tiles.Select(tile => tile.State));
        Assert.Equal("The preview took longer than 30 seconds.", model.Tiles[1].StateText);
        Assert.Equal("Windows does not know the culture.", model.Tiles[2].StateText);
        Assert.Null(model.Tiles[1].Image);
        Assert.Equal("Rendered 2 of 4 tiles; 2 failed.", model.Message);
    }

    [Fact]
    public async Task CancelStopsAfterTheTileBeingRendered()
    {
        var (model, _, preview, _) = Create();
        var first = new TaskCompletionSource<PreviewSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        preview.Render = (request, _) => request.Variant!.Culture == "fr" ? first.Task : Task.FromResult(FakeVariantPreview.Picture(request));
        await model.OpenAsync();

        var rendering = model.RenderCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => preview.Requests.Count == 1);
        Assert.True(model.IsRunning);
        Assert.True(model.Tiles[0].IsBusy);
        Assert.Equal(PreviewVariantTileState.Waiting, model.Tiles[1].State);
        model.CancelCommand.Execute(null);
        Assert.False(model.CancelCommand.CanExecute(null));
        first.SetResult(FakeVariantPreview.Picture(preview.Requests[0]));
        await rendering;

        Assert.Single(preview.Requests);
        Assert.Equal(PreviewVariantTileState.Done, model.Tiles[0].State);
        Assert.All(model.Tiles.Skip(1), tile => Assert.Equal(PreviewVariantTileState.NotRendered, tile.State));
        Assert.Equal("Cancelled. Rendered 1 of 4 tiles; 3 not rendered.", model.Message);
        Assert.False(model.IsRunning);
    }

    [Fact]
    public async Task AnEditLightsRenderAgainWithoutRendering()
    {
        var (model, _, preview, document) = Create();
        await model.OpenAsync();
        Assert.True(model.IsRenderHighlighted);
        await model.RenderCommand.ExecuteAsync(null);
        Assert.False(model.IsStale);
        Assert.False(model.IsRenderHighlighted);

        string changed = View.Replace("Hello", "Hallo", StringComparison.Ordinal);
        document.Content = changed;
        document.Content = changed + " ";

        Assert.True(model.IsStale);
        Assert.True(model.IsRenderHighlighted);
        Assert.Equal("The XAML changed since these tiles were rendered.", model.StaleText);
        Assert.Equal(4, preview.Requests.Count);

        await model.RenderCommand.ExecuteAsync(null);

        Assert.False(model.IsStale);
        Assert.Equal(8, preview.Requests.Count);
        Assert.All(preview.Requests.Skip(4), request => Assert.Equal(changed + " ", request.Text));
    }

    [Fact]
    public async Task MoreThanTwelveTilesCannotBeRenderedAndAcrossAndDownNeverMatch()
    {
        var (model, _, preview, _) = Create();
        await model.OpenAsync();
        model.Across = PreviewVariantDimension.Size;
        model.Down = PreviewVariantDimension.Scale;
        foreach (var option in model.Axes.SelectMany(axis => axis.Options).Where(option => option.Value.Dimension is PreviewVariantDimension.Size or PreviewVariantDimension.Scale))
            option.IsTicked = true;

        Assert.Equal("28 tiles is more than 12. Untick some values to render.", model.PlanText);
        Assert.True(model.HasProblem);
        Assert.False(model.RenderCommand.CanExecute(null));
        Assert.True(model.ShowsCustomSize);

        foreach (var option in model.Axes.Single(axis => axis.Dimension == PreviewVariantDimension.Size).Options.Skip(3)) option.IsTicked = false;
        Assert.Equal("12 tiles: 3 across, 4 down", model.PlanText);
        Assert.True(model.RenderCommand.CanExecute(null));
        Assert.False(model.ShowsCustomSize);

        model.Down = PreviewVariantDimension.Size;
        Assert.Equal(PreviewVariantDimension.Nothing, model.Across);
        Assert.Equal("3 tiles down", model.PlanText);
        Assert.Empty(preview.Requests);
    }

    [Fact]
    public async Task TheLastChoicesAreRememberedForTheSolution()
    {
        var (model, host, _, _) = Create();
        await model.OpenAsync();
        model.Across = PreviewVariantDimension.Theme;
        model.Axes.Single(axis => axis.Dimension == PreviewVariantDimension.Scale).Fixed = model.Axes.Single(axis => axis.Dimension == PreviewVariantDimension.Scale).Values[^1];
        model.CloseCommand.Execute(null);
        Assert.Equal([true, false], host.OverlayChanges);
        Assert.Equal(PreviewVariantDimension.Theme, host.Saved!.Across);

        var again = new PreviewVariantsViewModel(host, () => new FakeVariantPreview());
        await again.OpenAsync();

        Assert.Equal(PreviewVariantDimension.Theme, again.Across);
        Assert.Equal("2", again.Axes.Single(axis => axis.Dimension == PreviewVariantDimension.Scale).Fixed!.Key);
        Assert.Equal(["en-US · As the app · 200%", "en-US · Dark · 200%"], again.Plan!.Tiles.Select(tile => tile.Caption));
    }

    [Fact]
    public async Task ATileOpensOnItsOwnAndAllTilesSaveAsPng()
    {
        var (model, host, _, _) = Create();
        await model.OpenAsync();
        await model.RenderCommand.ExecuteAsync(null);

        model.OpenTileCommand.Execute(model.Tiles[0]);
        Assert.True(model.IsZoomed);
        Assert.Equal(1, model.Zoom);
        Assert.Equal("1 of 4", model.PositionText);
        Assert.False(model.PreviousCommand.CanExecute(null));
        model.NextCommand.Execute(null);
        Assert.Same(model.Tiles[1], model.SelectedTile);
        model.ZoomInCommand.Execute(null);
        Assert.Equal(1.5, model.Zoom);
        Assert.Equal(12, model.ZoomWidth);
        model.CopyImageCommand.Execute(null);
        Assert.Same(model.Tiles[1].Image, Assert.Single(host.Copied));
        model.EscapeCommand.Execute(null);
        Assert.False(model.IsZoomed);
        Assert.True(model.IsOpen);

        host.Folder = Path.Combine(_root, "Pictures");
        Directory.CreateDirectory(host.Folder);
        await model.SaveAllCommand.ExecuteAsync(null);

        Assert.Equal(["MainView - ar-SA.png", "MainView - de-DE.png", "MainView - en-US.png", "MainView - fr.png"],
            Directory.GetFiles(host.Folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(model.Tiles[0].Png, await File.ReadAllBytesAsync(Path.Combine(host.Folder, "MainView - fr.png")));
        Assert.StartsWith("Saved 4 pictures to ", model.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAXamlViewNothingOpens()
    {
        var (model, host, _, _) = Create();
        host.HasView = false;

        await model.OpenAsync();

        Assert.False(model.IsOpen);
        Assert.Equal(["Open a XAML view"], host.Statuses);
    }

    private (PreviewVariantsViewModel Model, FakeHost Host, FakeVariantPreview Preview, DocumentState Document) Create()
    {
        var document = new DocumentState(Path.Combine(Project, "MainView.xaml"), View);
        var host = new FakeHost(document, Project);
        var preview = new FakeVariantPreview();
        return (new PreviewVariantsViewModel(host, () => preview), host, preview, document);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition was not met in time.");
            await Task.Delay(10);
        }
    }

    private sealed class FakeHost(DocumentState document, string project) : IPreviewVariantHost
    {
        public bool HasView { get; set; } = true;
        public string? Folder { get; set; }
        public PreviewVariantChoices? Saved { get; private set; }
        public List<string> Statuses { get; } = [];
        public List<bool> OverlayChanges { get; } = [];
        public List<BitmapSource> Copied { get; } = [];
        public Dictionary<string, string> OpenTexts { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? WorkspacePath => Path.Combine(project, "App.sln");
        public CancellationToken Lifetime => CancellationToken.None;

        public PreviewVariantView? ActiveView(out string? problem)
        {
            problem = HasView ? null : "Open a XAML view";
            return HasView ? new(document, new ViewSnapshotProject(project), new SnapshotSettings(SnapshotSettings.DefaultScenario, 960, 640, SizeToRoot: true)) : null;
        }

        public IReadOnlyDictionary<string, string> OpenXamlTexts() => new Dictionary<string, string>(OpenTexts, StringComparer.OrdinalIgnoreCase);
        public Task<string?> PickFolderAsync(string title, string? initialDirectory) => Task.FromResult(Folder);

        public bool CopyImage(BitmapSource image)
        {
            Copied.Add(image);
            return true;
        }

        public void ReportStatus(string status) => Statuses.Add(status);
        public void PreviewVariantsOverlayChanged(bool isOpen) => OverlayChanges.Add(isOpen);
        public Task<PreviewVariantChoices?> LoadChoicesAsync(string workspacePath, CancellationToken token) => Task.FromResult(Saved);

        public Task SaveChoicesAsync(string workspacePath, PreviewVariantChoices choices, CancellationToken token)
        {
            Saved = choices;
            return Task.CompletedTask;
        }
    }

    /// <summary>Draws an 8 × 6 picture at the requested scale; anything but rendering is not expected here.</summary>
    internal sealed class FakeVariantPreview : IPreviewClient
    {
        private int _inFlight;
        public List<PreviewRequest> Requests { get; } = [];
        public int MostAtOnce { get; private set; }
        public Func<PreviewRequest, CancellationToken, Task<PreviewSnapshot>> Render { get; set; } = (request, _) => Task.FromResult(Picture(request));

        public static PreviewSnapshot Picture(PreviewRequest request)
        {
            double scale = request.Variant?.Scale ?? 1;
            int width = (int)Math.Ceiling(8 * scale), height = (int)Math.Ceiling(6 * scale);
            var pixels = new byte[width * height * 4];
            Array.Fill(pixels, (byte)0xFF);
            return new(request.Version, true, SnapshotPng.Encode(new SnapshotImage(width, height, pixels)), width, height, [], []);
        }

        public async Task<PreviewSnapshot> RenderAsync(PreviewRequest request, CancellationToken cancellationToken)
        {
            lock (Requests) Requests.Add(request);
            int now = Interlocked.Increment(ref _inFlight);
            MostAtOnce = Math.Max(MostAtOnce, now);
            try
            {
                return await Render(request, cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        }

        public event EventHandler<string>? Disconnected
        {
            add { }
            remove { }
        }

        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task<PreviewHostSession> GetSessionAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewSurfaceResponse> UpdateSurfaceAsync(PreviewSurfaceRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewSurfaceHeartbeat> HeartbeatSurfaceAsync(PreviewSurfaceHeartbeatRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewSnapshot> CaptureAsync(PreviewCaptureRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewInspection> InspectAsync(PreviewNodeRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewInspection> PickAsync(PreviewPickRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewEditResult> SetPropertyAsync(PreviewPropertyEdit request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewPropertyValidation> ValidatePropertyAsync(PreviewPropertyEdit request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewLayoutValidationResult> ValidateLayoutEditAsync(PreviewLayoutValidationRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<AppearanceResponse> GetAppearanceAsync(AppearanceRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<BindingSourceResponse> GetBindingSourceAsync(BindingSourceRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}

/// <summary>Preview variants inside the real shell: the designer's native preview stays hidden while the overlay is open.</summary>
public sealed class PreviewVariantsShellTests
{
    [Fact]
    public async Task TheOverlayOpensForTheActiveXamlViewAndKeepsTheNativePreviewHidden()
    {
        await using var test = new ShellTestContext();
        var shell = test.Shell;
        shell.PreviewVariantClients = () => new PreviewVariantsViewModelTests.FakeVariantPreview();
        await shell.OpenPreviewVariantsCommand.ExecuteAsync(null);
        Assert.Null(shell.PreviewVariants);
        Assert.StartsWith("Open a XAML view", shell.Status, StringComparison.Ordinal);

        string view = await test.CreateFileAsync("MainView.xaml", """<UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" />""");
        await shell.OpenDocumentAsync(view);
        await shell.OpenPreviewVariantsCommand.ExecuteAsync(null);

        var variants = Assert.IsType<PreviewVariantsViewModel>(shell.PreviewVariants);
        Assert.True(variants.IsOpen);
        Assert.True(shell.Designer.IsOverlayOpen);
        // Another overlay closing must not bring the native preview back over this one.
        shell.IsScaffoldOpen = true;
        shell.IsScaffoldOpen = false;
        Assert.True(shell.Designer.IsOverlayOpen);
        variants.CloseCommand.Execute(null);
        Assert.False(shell.Designer.IsOverlayOpen);
    }
}
