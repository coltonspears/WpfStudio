using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.Features.Snapshots;
using WpfStudio.Contracts;
using WpfStudio.Core.Imaging.SnapshotCompare;
using WpfStudio.Core.Wpf.Usage;
using WpfStudio.Runtime.Design;

namespace WpfStudio.App.Features.Showcase;

/// <summary>
/// A view or control in a window of its own, live: to use it, to photograph it, and to show others how it is used. It
/// has a preview process of its own, so the designer's stays as it is.
/// </summary>
public sealed partial class ShowcaseViewModel : ObservableObject, ISampleDataHost, IAsyncDisposable
{
    /// <summary>Device pixels per unit in the pictures: sharp on a screen at 200%, and in print.</summary>
    private const double PictureScale = 2;
    /// <summary>The size of a view that sets none itself, and of the page a control is shown on.</summary>
    internal static readonly System.Windows.Size ViewSize = new(800, 500), ControlSize = new(480, 320);
    private readonly IShowcaseHost _host;
    private readonly IPreviewClient _client;
    private readonly INarrator _narrator;
    private readonly IUiDispatcher _dispatcher;
    private readonly IMessenger _messenger;
    private readonly CancellationTokenSource _lifetime;
    private readonly string _root, _project;
    private CancellationTokenSource? _render;
    private PreviewReferenceSet? _references;
    private PreviewSnapshot? _snapshot;
    private long _version;
    private bool _opened, _sizeChosen, _settingSize, _disposed;

    public ShowcaseViewModel(IShowcaseHost host, string viewPath, IPreviewClient client, INarrator narrator, IUiDispatcher dispatcher, IMessenger messenger, string? controlType = null)
    {
        _host = host;
        _client = client;
        _narrator = narrator;
        _dispatcher = dispatcher;
        _messenger = messenger;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(host.Lifetime);
        ViewPath = viewPath;
        // Asked for once: another solution may be opened while this window stays, and what is made here belongs to this one.
        _root = host.DocumentationRoot(viewPath);
        _project = host.ProjectDirectory(viewPath);
        ShowcaseSubject view = new(Path.GetFileNameWithoutExtension(viewPath), "This view");
        Subjects = [view, .. host.ShowcaseControls(viewPath)];
        Subject = Subjects.FirstOrDefault(subject => controlType is not null && subject.ControlType == controlType) ?? view;
        Sample = Subject.Sample ?? "";
        Files = UsageFiles.For(_root, Subject.Name);
        _client.Disconnected += Disconnected;
        messenger.Register<ShowcaseViewModel, UsagePublishedMessage>(this, static (showcase, message) => showcase.Published(message));
        Title = UsageDraft.Title(Subject.Name);
        Steps.CollectionChanged += (_, _) => StepsChanged();
    }

    public string ViewPath { get; }
    /// <summary>The view, then the controls of its project.</summary>
    public IReadOnlyList<ShowcaseSubject> Subjects { get; }
    public SampleDataViewModel SampleData => field ??= new(this);
    public string WindowTitle => Subject.Name + " showcase — WpfStudio";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    public partial ShowcaseSubject Subject { get; set; }

    /// <summary>The markup that shows a control; empty for the view.</summary>
    [ObservableProperty]
    public partial string Sample { get; set; }

    [ObservableProperty]
    public partial double ViewWidth { get; set; } = ControlSize.Width;

    [ObservableProperty]
    public partial double ViewHeight { get; set; } = ControlSize.Height;

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    /// <summary>Why the view cannot be shown, or null.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyPictureCommand), nameof(SavePictureCommand), nameof(ToggleRecordingCommand), nameof(MakeVideoCommand), nameof(DraftStepsCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>The view as a picture, for when it is not live.</summary>
    [ObservableProperty]
    public partial byte[]? Picture { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleRecordingCommand))]
    public partial IPreviewInteractionSession? Session { get; private set; }

    /// <summary>The view takes the mouse and the keyboard.</summary>
    [ObservableProperty]
    public partial bool IsLive { get; private set; }

    public double ContentWidth => (_snapshot?.PixelWidth ?? 0) / PictureScale;
    public double ContentHeight => (_snapshot?.PixelHeight ?? 0) / PictureScale;

    /// <summary>A recording or a video is under way, and the view must stay as it is.</summary>
    public bool IsWorking => IsRecording || IsMakingVideo;
    private bool HasView => !_disposed && !IsBusy && _snapshot is { Success: true };

    /// <summary>Shows the view for the first time, and the script that was kept for it.</summary>
    public async Task OpenAsync()
    {
        _opened = true;
        if (await LoadScriptAsync()) await RenderAsync(live: true);
    }

    partial void OnSubjectChanging(ShowcaseSubject value)
    {
        if (_opened && !_disposed) KeepDraft();
    }

    partial void OnSubjectChanged(ShowcaseSubject value)
    {
        if (!_opened || _disposed) return;
        // Nothing of the former subject stays while the new one's script is read.
        _recordedSteps = [];
        UseRecordedStepsCommand.NotifyCanExecuteChanged();
        Sample = value.Sample ?? "";
        _sizeChosen = false;
        SetSize(ControlSize.Width, ControlSize.Height);
        ReopenAsync().Forget(Report);
    }

    private async Task ReopenAsync()
    {
        ShowsVideo = false;
        if (await LoadScriptAsync()) await RenderAsync(live: true);
    }

    partial void OnViewWidthChanged(double value) => SizeChosen();
    partial void OnViewHeightChanged(double value) => SizeChosen();

    private void SizeChosen()
    {
        if (_settingSize || !_opened || _disposed) return;
        _sizeChosen = true;
        RenderAsync(live: true, pause: true).Forget(Report);
    }

    private void SetSize(double width, double height)
    {
        _settingSize = true;
        try
        {
            ViewWidth = width;
            ViewHeight = height;
        }
        finally
        {
            _settingSize = false;
        }
    }

    private bool CanRefresh() => !IsWorking;

    /// <summary>Shows the view as the editor has it now, from its start.</summary>
    [RelayCommand(CanExecute = nameof(CanRefresh), AllowConcurrentExecutions = true)]
    private async Task RefreshAsync()
    {
        _references = null;
        if (ScriptProblem is not null)
        {
            // The file may have been corrected by now. What was written meanwhile is not lost.
            KeepDraft();
            if (!await LoadScriptAsync()) return;
        }
        await RenderAsync(live: true);
    }

    /// <summary>Draws the view anew. With <paramref name="pause"/> a later change that follows at once replaces this one.</summary>
    private async Task<PreviewSnapshot?> RenderAsync(bool live, bool pause = false, CancellationToken cancellationToken = default)
    {
        // A new picture of the view would end the recording of it.
        if (_disposed || IsRecording || IsMakingVideo && live) return null;
        _render?.Cancel();
        using var render = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, cancellationToken);
        _render = render;
        var token = render.Token;
        try
        {
            if (pause) await Task.Delay(300, token);
            IsBusy = true;
            Status = "Drawing the view…";
            var source = _host.ShowcaseSource(ViewPath);
            if (_references is null && source.Project.ResolveReferences is { } resolve)
            {
                try { _references = await resolve(token); }
                catch (Exception exception) when (exception is not OperationCanceledException) { _references = new([], [], [$"Project references could not be resolved: {exception.Message}"]); }
            }
            await SampleData.LoadAsync(token);
            EndLive();
            var snapshot = await _client.RenderAsync(Request(source), token);
            token.ThrowIfCancellationRequested();
            Show(snapshot);
            if (!snapshot.Success) return null;
            if (live) GoLive();
            return snapshot;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return null; }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Fail(exception.Message);
            // What was not expected is also reported.
            if (exception is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException) return null;
            throw;
        }
        finally
        {
            if (ReferenceEquals(_render, render))
            {
                _render = null;
                IsBusy = false;
            }
        }
    }

    private PreviewRequest Request(ViewSnapshotSource source)
    {
        // The designer's size and scenario are this view's; a control has a page of its own.
        var settings = source.Settings;
        if (Subject.IsControl) settings = new(SnapshotSettings.DefaultScenario, ViewWidth, ViewHeight, ApplicationResources: settings.ApplicationResources);
        else if (_sizeChosen) settings = settings with { Width = ViewWidth, Height = ViewHeight, SizeToRoot = false };
        var shown = source with { Settings = settings, Scenario = Subject.IsControl ? null : source.Scenario };
        if (Subject.IsControl)
            shown = shown with { ViewPath = Path.Combine(source.Project.Directory, Subject.Name + ".sample.xaml"), Text = UsageMarkup.Page(Sample, Subject.Namespace) };
        return shown.ToRequest(++_version, _references) with
        {
            Sample = settings.DesignTimeValues && settings.Mode == PreviewMode.Source ? SampleData.Settings : null,
            Variant = new(Scale: PictureScale)
        };
    }

    private void Show(PreviewSnapshot snapshot)
    {
        if (!snapshot.Success)
        {
            Fail(snapshot.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == "Error")?.Message ?? snapshot.Status ?? "The view could not be drawn.");
            return;
        }
        _snapshot = snapshot;
        Picture = snapshot.PngBytes;
        Problem = null;
        if (!_sizeChosen) SetSize(ContentWidth, ContentHeight);
        OnPropertyChanged(nameof(ContentWidth));
        OnPropertyChanged(nameof(ContentHeight));
        SampleData.Show(snapshot.DesignData);
        Status = _references?.Warnings is { Count: > 0 } warnings ? warnings[0] : "Use it as your users would. Refresh starts it again.";
    }

    private void Fail(string problem)
    {
        _snapshot = null;
        Picture = null;
        Problem = problem;
        Status = "The view could not be drawn";
    }

    // ------------------------------------------------------------------ Live

    private void GoLive()
    {
        if (_disposed || _snapshot?.Surface is not { } surface) return;
        var session = _client.CreateInteractionSession(surface);
        if (session is not { IsAvailable: true }) return;
        if (!ReferenceEquals(session, Session))
        {
            if (Session is { } former) former.Changed -= SessionChanged;
            Session = session;
            session.Changed += SessionChanged;
        }
        IsLive = !ShowsVideo;
    }

    private void EndLive()
    {
        IsLive = false;
        if (Session is not { } session) return;
        session.Changed -= SessionChanged;
        Session = null;
        LeaveAsync(session).Forget();

        static async Task LeaveAsync(IPreviewInteractionSession session)
        {
            try { await session.DeactivateAsync().ConfigureAwait(false); }
            // A surface that a newer render replaced is gone already.
            catch (Exception) { }
        }
    }

    private void SessionChanged(object? sender, PreviewInteractionEvent update) => _dispatcher.Post(() =>
    {
        if (_disposed || !ReferenceEquals(sender, Session)) return;
        if (!update.Available)
        {
            EndLive();
            Status = update.Status ?? "The view ended. Refresh to start it again.";
        }
        else if (!string.IsNullOrEmpty(update.Status)) Status = update.Status;
    });

    private void Disconnected(object? sender, string reason) => _dispatcher.Post(() =>
    {
        if (_disposed) return;
        EndLive();
        _snapshot = null;
        Status = reason;
    });

    // ------------------------------------------------------------------ Sample data

    string? ISampleDataHost.SampleViewPath => ViewPath;
    string? ISampleDataHost.SampleProjectDirectory => _host.ShowcaseSource(ViewPath).Project.Directory;
    void ISampleDataHost.SampleDataChanged() => RenderAsync(live: true).Forget(Report);
    void ISampleDataHost.ReportStatus(string status) => Status = status;
    void ISampleDataHost.OpenFile(string path) => _host.OpenFile(path);
    Task ISampleDataHost.AskAgentForSampleDataAsync(string viewPath) => _host.AskAgentForSampleDataAsync(viewPath);

    private void Report(Exception exception) => _dispatcher.Post(() => Status = exception.Message);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        KeepDraft();
        _disposed = true;
        _messenger.UnregisterAll(this);
        _client.Disconnected -= Disconnected;
        EndLive();
        await _lifetime.CancelAsync();
        await _client.DisposeAsync();
        await _keeping;
        DeletePlayed();
        _lifetime.Dispose();
    }
}
