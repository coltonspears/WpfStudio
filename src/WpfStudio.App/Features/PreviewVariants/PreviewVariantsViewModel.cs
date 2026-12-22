using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Snapshots;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Files.QuickLook;
using WpfStudio.Core.Imaging.SnapshotCompare;
using WpfStudio.Core.Wpf.PreviewVariants;
using WpfStudio.Runtime.Design;

namespace WpfStudio.App.Features.PreviewVariants;

/// <summary>
/// WPF › Preview variants…: the active view in several cultures, flow directions, themes, sizes and scales at once. One
/// dimension goes across, another down; each tile is rendered one after another through a preview process of its own,
/// so the designer's preview is never touched. Nothing is rendered until Render is pressed, and never on a keystroke:
/// an edit only lights Render again.
/// </summary>
public sealed partial class PreviewVariantsViewModel : ObservableObject
{
    private readonly IPreviewVariantHost _host;
    private readonly Func<IPreviewClient> _clients;
    private IPreviewClient? _client;
    private PreviewVariantView? _view;
    private PreviewVariantCatalog? _catalog;
    private PreviewVariantChoices _choices = PreviewVariantChoices.Initial;
    private string? _choicesWorkspace;
    private DocumentState? _watched;
    private CancellationTokenSource? _session;
    private CancellationTokenSource? _run;
    private bool _applying, _stopAfterTile, _textChanged, _choicesChanged;
    private long _version, _renderedVersion;
    private string? _lastFolder;

    public PreviewVariantsViewModel(IPreviewVariantHost host, Func<IPreviewClient> clients)
    {
        _host = host;
        _clients = clients;
        // The preview process ends with the shell, whether or not the overlay was closed first.
        host.Lifetime.Register(StopClient);
    }

    public IReadOnlyList<PreviewVariantSide> Sides { get; } =
        [new(PreviewVariantDimension.Nothing, "Nothing"), .. PreviewVariantCatalog.Dimensions.Select(dimension => new PreviewVariantSide(dimension, NameOf(dimension)))];

    public ObservableCollection<PreviewVariantAxisViewModel> Axes { get; } = [];
    public ObservableCollection<PreviewVariantTileViewModel> Tiles { get; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; } = "Preview variants";

    [ObservableProperty]
    public partial string Subtitle { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RenderCommand))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial PreviewVariantDimension Across { get; set; } = PreviewVariantDimension.Culture;

    [ObservableProperty]
    public partial PreviewVariantDimension Down { get; set; } = PreviewVariantDimension.Nothing;

    [ObservableProperty]
    public partial double CustomWidth { get; set; } = 1024;

    [ObservableProperty]
    public partial double CustomHeight { get; set; } = 768;

    [ObservableProperty]
    public partial bool ShowsCustomSize { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlanText), nameof(HasProblem))]
    [NotifyCanExecuteChangedFor(nameof(RenderCommand))]
    public partial PreviewVariantPlan? Plan { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RenderCommand), nameof(CancelCommand), nameof(SaveAllCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RenderLabel), nameof(IsRenderHighlighted))]
    public partial bool HasRendered { get; set; }

    /// <summary>The tiles no longer show what the XAML or the form says: Render again lights up.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRenderHighlighted))]
    public partial bool IsStale { get; set; }

    [ObservableProperty]
    public partial string StaleText { get; set; } = "";

    [ObservableProperty]
    public partial string ProgressText { get; set; } = "";

    [ObservableProperty]
    public partial string Message { get; set; } = "";

    [ObservableProperty]
    public partial int Columns { get; set; } = 1;

    /// <summary>The tile shown on its own, zoomable; null while the grid shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZoomed), nameof(ZoomWidth), nameof(ZoomHeight), nameof(PositionText))]
    [NotifyCanExecuteChangedFor(nameof(PreviousCommand), nameof(NextCommand), nameof(CopyImageCommand))]
    public partial PreviewVariantTileViewModel? SelectedTile { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoomText), nameof(ZoomWidth), nameof(ZoomHeight))]
    public partial double Zoom { get; set; } = 1;

    public string RenderLabel => HasRendered ? "Render again" : "Render";
    /// <summary>Render is the thing to do: nothing is rendered yet, or what is shown is out of date.</summary>
    public bool IsRenderHighlighted => !HasRendered || IsStale;
    public string PlanText => Plan?.Problem ?? Plan?.Summary ?? "";
    public bool HasProblem => Plan?.Problem is not null;
    public bool IsZoomed => SelectedTile is not null;
    public string ZoomText => QuickLookZoom.Percent(Zoom);
    public double ZoomWidth => (SelectedTile?.PixelWidth ?? 0) * Zoom;
    public double ZoomHeight => (SelectedTile?.PixelHeight ?? 0) * Zoom;
    public string PositionText => SelectedTile is null ? "" : $"{Tiles.IndexOf(SelectedTile) + 1} of {Tiles.Count}";

    internal static string NameOf(PreviewVariantDimension dimension) => dimension switch
    {
        PreviewVariantDimension.Size => "Size",
        PreviewVariantDimension.Culture => "Culture",
        PreviewVariantDimension.Flow => "Flow direction",
        PreviewVariantDimension.Theme => "Theme",
        PreviewVariantDimension.Scale => "Scale",
        _ => "Nothing",
    };

    partial void OnIsOpenChanged(bool value) => _host.PreviewVariantsOverlayChanged(value);
    partial void OnIsRunningChanged(bool value) => UpdateStale();

    partial void OnAcrossChanged(PreviewVariantDimension value)
    {
        if (_applying) return;
        if (value != PreviewVariantDimension.Nothing && Down == value) Down = PreviewVariantDimension.Nothing;
        ChoicesChanged();
    }

    partial void OnDownChanged(PreviewVariantDimension value)
    {
        if (_applying) return;
        if (value != PreviewVariantDimension.Nothing && Across == value) Across = PreviewVariantDimension.Nothing;
        ChoicesChanged();
    }

    partial void OnCustomWidthChanged(double value)
    {
        if (!_applying) ChoicesChanged();
    }

    partial void OnCustomHeightChanged(double value)
    {
        if (!_applying) ChoicesChanged();
    }

    /// <summary>
    /// WPF › Preview variants…: opens the form for the active XAML view, with the cultures and themes found in its project and
    /// the choices last used in this solution. Renders nothing.
    /// </summary>
    public async Task OpenAsync()
    {
        if (IsOpen) return;
        if (_host.ActiveView(out string? problem) is not { } view)
        {
            _host.ReportStatus(problem ?? "Open a XAML view to see its variants");
            return;
        }
        if (_view is null || !string.Equals(_view.Document.Path, view.Document.Path, StringComparison.OrdinalIgnoreCase)) ClearTiles();
        _view = view;
        Watch(view.Document);
        // Edits made while the overlay was closed count as well.
        if (HasRendered && view.Document.Version != _renderedVersion)
        {
            _textChanged = true;
            UpdateStale();
        }
        Message = "";
        Subtitle = Path.GetFileName(view.Document.Path) + " · finding the project's cultures and themes…";
        var session = _session = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        IsOpen = true;
        IsLoading = true;
        try
        {
            if (_host.WorkspacePath is { } workspace && !string.Equals(workspace, _choicesWorkspace, StringComparison.OrdinalIgnoreCase))
            {
                _choices = await _host.LoadChoicesAsync(workspace, session.Token) ?? PreviewVariantChoices.Initial;
                _choicesWorkspace = workspace;
            }
            // Taken on the UI thread; the walk runs on a pool thread.
            var openTexts = _host.OpenXamlTexts();
            string projectDirectory = view.Project.Directory;
            string? output = string.IsNullOrWhiteSpace(view.Project.AssemblyPath) ? null : Path.GetDirectoryName(view.Project.AssemblyPath);
            PreviewVariantScan scan;
            string found;
            try
            {
                scan = await Task.Run(() => PreviewVariantDiscovery.Scan(projectDirectory, output, openTexts, session.Token), session.Token);
                found = Found(scan);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The fixed sizes, scales and the cultures always offered still work.
                scan = new([], []);
                found = "the project's cultures and themes could not be read: " + exception.Message;
            }
            if (!ReferenceEquals(_session, session)) return;
            _catalog = PreviewVariantCatalog.Create(scan.Cultures, scan.Themes);
            Apply(_choices.Normalize(_catalog));
            Subtitle = Path.GetFileName(view.Document.Path) + " · " + found;
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (ReferenceEquals(_session, session)) IsLoading = false;
        }
    }

    private static string Found(PreviewVariantScan scan)
    {
        string cultures = scan.Cultures.Count switch { 0 => "no cultures", 1 => "1 culture", int count => $"{count} cultures" };
        string themes = scan.Themes.Count switch { 0 => "no themes", 1 => "1 theme", int count => $"{count} themes" };
        return $"{cultures} and {themes} found in the project";
    }

    /// <summary>Shows <paramref name="choices"/> in the form, already within what the catalog offers.</summary>
    private void Apply(PreviewVariantChoices choices)
    {
        _applying = true;
        try
        {
            Across = choices.Across;
            Down = choices.Down;
            CustomWidth = choices.CustomWidth;
            CustomHeight = choices.CustomHeight;
            Axes.Clear();
            foreach (var dimension in PreviewVariantCatalog.Dimensions)
                Axes.Add(new(dimension, _catalog!, choices.AxisOf(dimension)!, choices.Varies(dimension), ChoicesChanged));
        }
        finally
        {
            _applying = false;
        }
        UpdatePlan();
    }

    private void ChoicesChanged()
    {
        if (_applying) return;
        foreach (var axis in Axes) axis.IsVarying = axis.Dimension == Across || axis.Dimension == Down;
        UpdatePlan();
        if (HasRendered)
        {
            _choicesChanged = true;
            UpdateStale();
        }
    }

    private PreviewVariantChoices CurrentChoices() => new(Across, Down, [.. Axes.Select(axis => axis.ToAxis())], CustomWidth, CustomHeight);

    private void UpdatePlan()
    {
        if (_catalog is null || _view is null)
        {
            Plan = null;
            return;
        }
        _choices = CurrentChoices();
        Plan = PreviewVariantPlan.Create(_catalog, _choices, Path.GetFileName(_view.Document.Path));
        ShowsCustomSize = Axes.FirstOrDefault(axis => axis.Dimension == PreviewVariantDimension.Size)?.Has(PreviewVariantCatalog.CustomSize) == true;
    }

    private void UpdateStale()
    {
        IsStale = HasRendered && !IsRunning && (_textChanged || _choicesChanged);
        StaleText = !IsStale ? "" : _textChanged ? "The XAML changed since these tiles were rendered." : "The choices changed since these tiles were rendered.";
    }

    private bool CanRender() => !IsRunning && !IsLoading && Plan is { CanRender: true };

    /// <summary>
    /// Renders every tile of the plan, one after another, from the view's text as it is now. A tile that fails shows why
    /// and the rest go on; Cancel stops after the tile being rendered.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRender))]
    private async Task RenderAsync()
    {
        if (!CanRender() || _view is not { } view || Plan is not { CanRender: true } plan) return;
        SaveChoices();
        string text = view.Document.Content;
        _renderedVersion = view.Document.Version;
        _textChanged = false;
        _choicesChanged = false;
        _stopAfterTile = false;
        SelectedTile = null;
        Tiles.Clear();
        foreach (var tile in plan.Tiles) Tiles.Add(new(tile));
        Columns = plan.Columns;
        HasRendered = true;
        Message = "";
        var run = _run = CancellationTokenSource.CreateLinkedTokenSource(_session?.Token ?? _host.Lifetime);
        IsRunning = true;
        int rendered = 0, failed = 0;
        bool stopped = false;
        try
        {
            ProgressText = "Starting the preview…";
            var openTexts = _host.OpenXamlTexts();
            var references = await ResolveReferencesAsync(view.Project, run.Token);
            var themes = await Task.Run(() => ReadThemes(plan, openTexts), run.Token);
            var client = _client ??= _clients();
            var source = new ViewSnapshotSource(view.Document.Path, text, view.Project, view.Settings with { Mode = PreviewMode.Source }, null, view.SymbolDirectories);
            for (int index = 0; index < Tiles.Count; index++)
            {
                var tile = Tiles[index];
                run.Token.ThrowIfCancellationRequested();
                if (_stopAfterTile)
                {
                    stopped = true;
                    break;
                }
                ProgressText = $"Rendering {index + 1} of {Tiles.Count}: {tile.Caption}";
                tile.Start();
                await RenderTileAsync(client, source, references, themes, tile, run.Token);
                if (tile.State == PreviewVariantTileState.Done) rendered++; else failed++;
                SaveAllCommand.NotifyCanExecuteChanged();
            }
        }
        catch (OperationCanceledException)
        {
            stopped = true;
        }
        catch (Exception exception)
        {
            // Outside any one tile, such as the preview process failing to start: every tile still waiting says so.
            foreach (var tile in Tiles.Where(tile => tile.State is PreviewVariantTileState.Waiting or PreviewVariantTileState.Rendering))
            {
                tile.Fail(exception.Message);
                failed++;
            }
        }
        finally
        {
            foreach (var tile in Tiles) tile.Skip();
            if (ReferenceEquals(_run, run)) _run = null;
            run.Dispose();
            ProgressText = "";
            IsRunning = false;
            SaveAllCommand.NotifyCanExecuteChanged();
        }
        // Closed meanwhile: the tiles left say they were not rendered, and there is no one to tell.
        if (!IsOpen) return;
        int total = Tiles.Count, skipped = total - rendered - failed;
        string summary = (stopped ? "Cancelled. " : "") + (rendered == total ? $"Rendered {Count(total, "tile")}."
            : $"Rendered {rendered} of {Count(total, "tile")}" + (failed > 0 ? $"; {failed} failed" : "") + (skipped > 0 ? $"; {skipped} not rendered" : "") + ".");
        Message = summary;
        _host.ReportStatus("Preview variants: " + summary);
    }

    private async Task RenderTileAsync(IPreviewClient client, ViewSnapshotSource source, PreviewReferenceSet? references, IReadOnlyDictionary<string, ThemeText> themes,
        PreviewVariantTileViewModel tile, CancellationToken token)
    {
        string? themeText = null;
        if (tile.Tile.ThemePath is { } themePath)
        {
            if (!themes.TryGetValue(themePath, out var theme) || theme.Text is null)
            {
                tile.Fail(theme?.Problem ?? Path.GetFileName(themePath) + " could not be read.");
                return;
            }
            themeText = theme.Text;
        }
        long version = Interlocked.Increment(ref _version);
        var request = source.ToRequest(version, references) with
        {
            Width = tile.Tile.Width ?? source.Settings.Width,
            Height = tile.Tile.Height ?? source.Settings.Height,
            SizeToRoot = tile.Tile.Width is null && source.Settings.SizeToRoot,
            Mode = PreviewMode.Source,
            // A scenario restarts the preview process for every render and may create the view itself; variants show the view with its design-time data.
            Scenario = null,
            Variant = tile.Tile.ToSettings(themeText),
        };
        PreviewSnapshot snapshot;
        try
        {
            snapshot = await client.RenderAsync(request, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            tile.Fail(exception.Message);
            return;
        }
        if (snapshot.Version != version)
        {
            tile.Fail("The preview answered an earlier request. Render again.");
            return;
        }
        if (!snapshot.Success || snapshot.PngBytes is not { Length: > 0 } png)
        {
            tile.Fail(snapshot.Status ?? snapshot.Diagnostics.FirstOrDefault()?.Message ?? "The view could not be rendered.");
            return;
        }
        var picture = await Task.Run(() => Decode(png), token);
        if (picture.Image is null) tile.Fail(picture.Problem ?? "The picture could not be read.");
        else tile.Succeed(png, picture.Image, picture.Width, picture.Height);
    }

    private static async Task<PreviewReferenceSet?> ResolveReferencesAsync(ViewSnapshotProject project, CancellationToken token)
    {
        if (project.ResolveReferences is not { } resolve) return null;
        try
        {
            return await resolve(token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The view still renders from the build output; a type it cannot find shows on its tile.
            return new([], [], [$"Project references could not be resolved: {exception.Message}"]);
        }
    }

    private sealed record ThemeText(string? Text, string? Problem);

    /// <summary>Each theme the plan uses, once: the editor's text when the dictionary is open, else the file.</summary>
    private static Dictionary<string, ThemeText> ReadThemes(PreviewVariantPlan plan, IReadOnlyDictionary<string, string> openTexts)
    {
        var texts = new Dictionary<string, ThemeText>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in plan.Tiles.Select(tile => tile.ThemePath).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string full = Path.GetFullPath(path);
            if (openTexts.TryGetValue(full, out string? open))
            {
                texts[path] = new(open, null);
                continue;
            }
            try
            {
                texts[path] = new(File.ReadAllText(full), null);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                texts[path] = new(null, $"{Path.GetFileName(path)} could not be read: {exception.Message}");
            }
        }
        return texts;
    }

    private static (BitmapSource? Image, int Width, int Height, string? Problem) Decode(byte[] png)
    {
        try
        {
            var image = SnapshotPng.Decode(png);
            var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, image.Pixels, image.Stride);
            bitmap.Freeze();
            return (bitmap, image.Width, image.Height, null);
        }
        catch (InvalidDataException exception)
        {
            return (null, 0, 0, "The picture could not be read: " + exception.Message);
        }
    }

    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        _stopAfterTile = true;
        ProgressText = "Stopping after this tile…";
        CancelCommand.NotifyCanExecuteChanged();
    }

    private bool CanCancel() => IsRunning && !_stopAfterTile;

    /// <summary>Shows a tile on its own at 100%, with Previous and Next.</summary>
    [RelayCommand]
    private void OpenTile(PreviewVariantTileViewModel? tile)
    {
        if (tile is null || !Tiles.Contains(tile)) return;
        SelectedTile = tile;
        Zoom = 1;
    }

    private bool CanPrevious() => SelectedTile is { } tile && Tiles.IndexOf(tile) > 0;
    private bool CanNext() => SelectedTile is { } tile && Tiles.IndexOf(tile) is int index && index >= 0 && index < Tiles.Count - 1;

    [RelayCommand(CanExecute = nameof(CanPrevious))]
    private void Previous()
    {
        if (CanPrevious()) SelectedTile = Tiles[Tiles.IndexOf(SelectedTile!) - 1];
    }

    [RelayCommand(CanExecute = nameof(CanNext))]
    private void Next()
    {
        if (CanNext()) SelectedTile = Tiles[Tiles.IndexOf(SelectedTile!) + 1];
    }

    [RelayCommand]
    private void BackToGrid() => SelectedTile = null;

    [RelayCommand]
    private void ZoomIn() => Zoom = QuickLookZoom.In(Zoom);

    [RelayCommand]
    private void ZoomOut() => Zoom = QuickLookZoom.Out(Zoom);

    [RelayCommand]
    private void ActualSize() => Zoom = 1;

    private bool CanCopyImage() => SelectedTile?.Image is not null;

    [RelayCommand(CanExecute = nameof(CanCopyImage))]
    private void CopyImage()
    {
        if (SelectedTile is not { Image: { } image } tile) return;
        Message = _host.CopyImage(image) ? $"Copied {tile.Caption}." : "The clipboard is in use by another application. Try again.";
    }

    private bool CanSaveAll() => !IsRunning && Tiles.Any(tile => tile.Png is not null);

    /// <summary>Save all as PNG…: every rendered tile into a chosen folder, named after the view and the tile's caption.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveAll))]
    private async Task SaveAllAsync()
    {
        var files = Tiles.Where(tile => tile.Png is not null).Select(tile => (tile.FileName, Png: tile.Png!)).ToList();
        if (files.Count == 0) return;
        if (await _host.PickFolderAsync("Save all tiles as PNG", _lastFolder) is not { } folder) return;
        _lastFolder = folder;
        try
        {
            await Task.Run(() =>
            {
                foreach (var (name, png) in files) File.WriteAllBytes(Path.Combine(folder, name), png);
            }, _host.Lifetime);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Message = "The pictures could not be saved: " + exception.Message;
            return;
        }
        int left = Tiles.Count - files.Count;
        Message = $"Saved {Count(files.Count, "picture")} to {folder}" + (left > 0 ? $". {Count(left, "tile")} without a picture left out." : ".");
        _host.ReportStatus(Message);
    }

    /// <summary>Esc: back to the grid from a single tile, otherwise close.</summary>
    [RelayCommand]
    private void Escape()
    {
        if (SelectedTile is not null) SelectedTile = null;
        else Close();
    }

    /// <summary>Closes the overlay, stops a render at once and ends the preview process; the tiles stay for the next open on the same view.</summary>
    [RelayCommand]
    private void Close()
    {
        if (!IsOpen) return;
        SaveChoices();
        CancelSession();
        Watch(null);
        IsLoading = false;
        SelectedTile = null;
        IsOpen = false;
        StopClient();
    }

    /// <summary>Another workspace opened, or it closed: its view, tiles and choices no longer apply.</summary>
    public void WorkspaceChanged(string? workspacePath)
    {
        if (string.Equals(workspacePath, _choicesWorkspace, StringComparison.OrdinalIgnoreCase)) return;
        Close();
        CancelSession();
        ClearTiles();
        _view = null;
        _catalog = null;
        _choicesWorkspace = null;
        _choices = PreviewVariantChoices.Initial;
        Axes.Clear();
        Plan = null;
    }

    private void SaveChoices()
    {
        if (_catalog is null || _choicesWorkspace is not { } workspace) return;
        _host.SaveChoicesAsync(workspace, _choices, _host.Lifetime).Forget(fault => _host.ReportStatus("Preview variant choices could not be saved: " + fault.Message));
    }

    private void CancelSession()
    {
        var session = _session;
        _session = null;
        var run = _run;
        _run = null;
        try
        {
            run?.Cancel();
            session?.Cancel();
        }
        catch (ObjectDisposedException) { /* The run ended meanwhile. */ }
        session?.Dispose();
    }

    private void ClearTiles()
    {
        SelectedTile = null;
        Tiles.Clear();
        HasRendered = false;
        _textChanged = false;
        _choicesChanged = false;
        UpdateStale();
        Message = "";
        SaveAllCommand.NotifyCanExecuteChanged();
    }

    private void Watch(DocumentState? document)
    {
        if (ReferenceEquals(_watched, document)) return;
        if (_watched is not null) _watched.ContentChanged -= OnContentChanged;
        _watched = document;
        if (document is not null) document.ContentChanged += OnContentChanged;
    }

    /// <summary>Only remembers that the text changed: nothing is rendered or compared on a keystroke.</summary>
    private void OnContentChanged(object? sender, EventArgs e)
    {
        if (_textChanged || !HasRendered) return;
        _textChanged = true;
        UpdateStale();
    }

    private void StopClient()
    {
        var client = _client;
        _client = null;
        client?.DisposeAsync().AsTask().Forget();
    }
}
