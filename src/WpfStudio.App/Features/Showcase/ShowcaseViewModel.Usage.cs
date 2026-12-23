using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Contracts;
using WpfStudio.Core.Wpf.Usage;
using WpfStudio.Runtime.Design;

namespace WpfStudio.App.Features.Showcase;

/// <summary>The usage video: its script, making it, and playing it.</summary>
public sealed partial class ShowcaseViewModel
{
    private const string WindowsVoice = "The Windows voice";
    private const string NoVoice = "No voice";
    private IReadOnlyList<UsagePropertyNote>? _notes;
    private string? _played;
    private int _stillsShown;

    public ObservableCollection<UsageStepViewModel> Steps { get; } = [];
    /// <summary>The names a step can call the parts of the view by.</summary>
    public ObservableCollection<string> Targets { get; } = [];
    public ObservableCollection<string> Voices { get; } = [WindowsVoice, NoVoice];

    [ObservableProperty]
    public partial string Title { get; set; } = "";

    /// <summary>What the control is for, as Markdown; the first text of its page.</summary>
    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    [ObservableProperty]
    public partial string Voice { get; set; } = WindowsVoice;

    [ObservableProperty]
    public partial bool Captions { get; set; } = true;

    [ObservableProperty]
    public partial bool Dark { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWorking))]
    [NotifyCanExecuteChangedFor(nameof(MakeVideoCommand), nameof(ToggleRecordingCommand), nameof(DraftStepsCommand), nameof(UseRecordedStepsCommand))]
    public partial bool IsMakingVideo { get; private set; }

    /// <summary>How much of the video is made, from 0 to 1.</summary>
    [ObservableProperty]
    public partial double Progress { get; private set; }

    /// <summary>The video the window plays: a copy, so that the file itself can be made again meanwhile.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVideo))]
    public partial string? PlayedVideo { get; private set; }

    public bool HasVideo => PlayedVideo is not null;

    /// <summary>The window shows the video instead of the view.</summary>
    [ObservableProperty]
    public partial bool ShowsVideo { get; set; }

    public bool HasSteps => Steps.Count > 0;
    public UsageFiles Files => UsageFiles.For(_host.DocumentationRoot(ViewPath), Subject.Name);

    partial void OnShowsVideoChanged(bool value) => IsLive = !value && Session is not null && !IsMakingVideo;

    private void StepsChanged()
    {
        for (int index = 0; index < Steps.Count; index++) Steps[index].Number = index + 1;
        OnPropertyChanged(nameof(HasSteps));
        MakeVideoCommand.NotifyCanExecuteChanged();
    }

    private void SetSteps(IEnumerable<PreviewDemoStep> steps)
    {
        Steps.Clear();
        foreach (var step in steps) Steps.Add(new(step));
    }

    private UsageScript Script => new(Title.Trim() is { Length: > 0 } title ? title : UsageDraft.Title(Subject.Name), [.. Steps.Select(step => step.ToStep())],
        Path.GetRelativePath(_host.DocumentationRoot(ViewPath), ViewPath).Replace('\\', '/'), Subject.IsControl ? Sample.Trim() : null,
        Summary.Trim() is { Length: > 0 } summary ? summary : null, Voice == WindowsVoice ? null : Voice == NoVoice ? "" : Voice, Captions, Dark, _notes,
        _sizeChosen ? ViewWidth : null, _sizeChosen ? ViewHeight : null);

    private async Task LoadScriptAsync()
    {
        var files = Files;
        UsageScript? script = null;
        try { script = await UsageScript.LoadAsync(files.Script, _lifetime.Token); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException) { Status = exception.Message; }
        Title = script?.Title ?? UsageDraft.Title(Subject.Name);
        Summary = script?.Summary ?? "";
        Captions = script?.Captions ?? true;
        Dark = script?.Dark ?? false;
        _notes = script?.Properties;
        if (script is { Width: { } width, Height: { } height })
        {
            _sizeChosen = true;
            SetSize(width, height);
        }
        if (Subject.IsControl && script?.Sample is { Length: > 0 } sample) Sample = sample;
        string voice = script?.Voice switch { null => WindowsVoice, "" => NoVoice, var name => name };
        if (!Voices.Contains(voice)) Voices.Add(voice);
        Voice = voice;
        SetSteps(script?.Steps ?? []);
        if (File.Exists(files.Video)) Play(files.Video, show: false);
        else StopPlaying();
        if (Voices.Count <= 3) await LoadVoicesAsync();
    }

    private async Task LoadVoicesAsync()
    {
        var voices = await Task.Run(() => _narrator.Voices, _lifetime.Token);
        foreach (var voice in voices)
            if (!Voices.Contains(voice.Name)) Voices.Add(voice.Name);
    }

    [RelayCommand]
    private void AddStep(UsageStepViewModel? after) => Steps.Insert(after is null ? Steps.Count : Steps.IndexOf(after) + 1, new(new()));

    [RelayCommand]
    private void RemoveStep(UsageStepViewModel step) => Steps.Remove(step);

    [RelayCommand]
    private void MoveStepUp(UsageStepViewModel step) => Move(step, -1);

    [RelayCommand]
    private void MoveStepDown(UsageStepViewModel step) => Move(step, 1);

    private void Move(UsageStepViewModel step, int by)
    {
        int from = Steps.IndexOf(step), to = from + by;
        if (from >= 0 && to >= 0 && to < Steps.Count) Steps.Move(from, to);
    }

    private bool CanDraftSteps() => HasView && !IsWorking;

    /// <summary>Fills the script with a step for everything that can be used in the view.</summary>
    [RelayCommand(CanExecute = nameof(CanDraftSteps))]
    private Task DraftStepsAsync() => TryAsync(async () =>
    {
        if (await DescribeAsync() is not { } control) return;
        SetSteps(UsageDraft.Steps(Title, control));
        Status = Steps.Count == 1 ? "Nothing in this view can be clicked or typed into, so the video only shows it." : "A first draft. Put it into your own words, or let the agent do it.";
    });

    /// <summary>Reads what a step can name, for the lists that offer it.</summary>
    [RelayCommand]
    private Task ListTargetsAsync() => TryAsync(async () =>
    {
        if (HasView && !IsWorking) await DescribeAsync();
    });

    private async Task<PreviewDemoDescription?> DescribeAsync()
    {
        var control = await _client.DescribeDemoAsync(new(_snapshot!.Version), _lifetime.Token);
        if (!control.Available)
        {
            Status = control.Error ?? "The view cannot be read now. Refresh it and try again.";
            return null;
        }
        var names = (control.Targets ?? []).Select(target => target.Name).Append("data").ToArray();
        if (!names.SequenceEqual(Targets))
        {
            foreach (string gone in Targets.Except(names).ToArray()) Targets.Remove(gone);
            foreach (string name in names)
                if (!Targets.Contains(name)) Targets.Add(name);
        }
        return control;
    }

    private bool CanMakeVideo() => HasView && HasSteps && !IsWorking;

    /// <summary>Plays the steps in a fresh view and keeps the video, its pictures and its page in docs/controls.</summary>
    [RelayCommand(CanExecute = nameof(CanMakeVideo), IncludeCancelCommand = true)]
    private async Task MakeVideoAsync(CancellationToken cancellationToken)
    {
        IsMakingVideo = true;
        ShowsVideo = false;
        Progress = 0;
        _stillsShown = 0;
        foreach (var step in Steps) step.Problem = null;
        try
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
            // Drawn anew and out of the user's reach: the video starts where a new user does, and a stray click is not in it.
            if (await RenderAsync(live: false, cancellationToken: cancel.Token) is not { } view) return;
            var files = Files;
            Status = "Reading the narration aloud…";
            var progress = new Progress<PreviewDemoStatus>(ShowProgress);
            var video = await UsageVideoMaker.PublishAsync(_client, view, Script, files, _narrator, progress, cancel.Token);
            for (int index = 0; index < Steps.Count && index < video.Results.Count; index++) Steps[index].Problem = video.Results[index].Problem;
            Play(files.Video);
            int problems = video.Results.Count(result => result.Problem is not null);
            Status = problems > 0 ? $"The video is made, but {problems} of its steps could not be done. They say why."
                : video.VoiceProblem is { } silent ? "The video is made without a voice. " + silent
                : "Made " + files.Page;
            _messenger.Send(new UsagePublishedMessage(this, files.Directory, Subject.Name));
        }
        catch (OperationCanceledException) { Status = "The video was not made"; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException) { Status = exception.Message; }
        finally
        {
            IsMakingVideo = false;
            foreach (var step in Steps) step.IsPlaying = false;
            if (!_disposed && _snapshot is not null)
            {
                Picture = _snapshot.PngBytes;
                GoLive();
            }
        }
    }

    private void ShowProgress(PreviewDemoStatus status)
    {
        if (!IsMakingVideo || status.Steps == 0) return;
        Progress = (double)status.Step / (status.Steps + 1);
        if (status.Stage == PreviewDemoStage.Recording) Status = status.Step == 0 ? "Recording…" : $"Recording step {status.Step} of {status.Steps}…";
        for (int index = 0; index < Steps.Count; index++) Steps[index].IsPlaying = index == status.Step - 1;
        // The picture of the last step done, while its folder still exists.
        if (status.Results is not { } results || results.Count <= _stillsShown || results[^1].StillPath is not { } still) return;
        _stillsShown = results.Count;
        try { Picture = File.ReadAllBytes(still); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>An agent, or another window, made the files shown here.</summary>
    private void Published(UsagePublishedMessage message)
    {
        if (ReferenceEquals(message.Sender, this)) return;
        _dispatcher.Post(() =>
        {
            if (_disposed || IsWorking || !string.Equals(message.Folder, Files.Directory, StringComparison.OrdinalIgnoreCase)) return;
            ShowPublishedAsync().Forget(Report);
        });
    }

    private async Task ShowPublishedAsync()
    {
        await LoadScriptAsync();
        // The live view follows the script: another size, or other markup.
        if (HasVideo) await RenderAsync(live: true);
        ShowsVideo = HasVideo;
        Status = "The agent made a new video. Its script is here to change.";
    }

    /// <summary>Asks the coding agent to look at the control, write the script and make the video.</summary>
    [RelayCommand]
    private async Task AskAgentAsync()
    {
        // The agent reads the steps that are here, so what the user drafted or recorded is its start.
        if (HasSteps) await TryAsync(() => Script.SaveAsync(Files.Script, _lifetime.Token));
        await _host.AskAgentForUsageAsync(ViewPath, Subject.ControlType);
        Status = "The request is in your agent's prompt. Read it there and send it.";
    }

    [RelayCommand]
    private Task OpenPageAsync() => TryAsync(() =>
    {
        if (File.Exists(Files.Page)) _host.OpenFile(Files.Page);
        else Status = "The page is written with the first video";
        return Task.CompletedTask;
    });

    [RelayCommand]
    private void OpenFolder()
    {
        if (Directory.Exists(Files.Directory)) _host.Reveal(File.Exists(Files.Video) ? Files.Video : Files.Directory);
        else Status = "The folder is made with the first video or recording";
    }

    // ------------------------------------------------------------------ Playing

    private void Play(string path, bool show = true)
    {
        StopPlaying();
        string copy = Path.Combine(Path.GetTempPath(), $"wpfstudio-showcase-{Guid.NewGuid():N}.mp4");
        try { File.Copy(path, copy); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = exception.Message;
            return;
        }
        _played = copy;
        PlayedVideo = copy;
        ShowsVideo = show;
    }

    private void StopPlaying()
    {
        ShowsVideo = false;
        PlayedVideo = null;
        DeletePlayed();
    }

    private void DeletePlayed()
    {
        if (_played is not { } path) return;
        _played = null;
        // The player closes the file a moment after it is told to.
        DeleteLaterAsync(path).Forget();

        static async Task DeleteLaterAsync(string path)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    File.Delete(path);
                    return;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { await Task.Delay(500).ConfigureAwait(false); }
            }
        }
    }
}
