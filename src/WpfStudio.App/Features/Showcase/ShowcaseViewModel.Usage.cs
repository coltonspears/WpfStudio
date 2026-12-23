using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;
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
    [NotifyCanExecuteChangedFor(nameof(MakeVideoCommand), nameof(ToggleRecordingCommand), nameof(DraftStepsCommand), nameof(UseRecordedStepsCommand), nameof(RefreshCommand), nameof(DiscardEditsCommand))]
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
    public UsageFiles Files { get; private set; }

    /// <summary>Why the script that was kept cannot be read, or null. Until it can, nothing is written over it.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MakeVideoCommand))]
    public partial string? ScriptProblem { get; private set; }

    /// <summary>Why the steps shown are not the ones the last video was made of, or null.</summary>
    [ObservableProperty]
    public partial string? DraftNotice { get; private set; }

    /// <summary>The script as its file has it, or an empty one; null while it is being read.</summary>
    private UsageScript? _kept;
    private bool _hasDraft;
    private Task _keeping = Task.CompletedTask;
    private int _loads;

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
        Path.GetRelativePath(_root, ViewPath).Replace('\\', '/'), Subject.IsControl ? Sample.Trim() : null,
        Summary.Trim() is { Length: > 0 } summary ? summary : null, Voice == WindowsVoice ? null : Voice == NoVoice ? "" : Voice, Captions, Dark, _notes,
        _sizeChosen ? ViewWidth : null, _sizeChosen ? ViewHeight : null, Subject.ControlType);

    /// <summary>
    /// Shows the script kept for the subject, with the changes to it that no video was made of. False when another subject
    /// was chosen meanwhile, whose own script is on its way.
    /// </summary>
    private async Task<bool> LoadScriptAsync(bool withDraft = true)
    {
        int load = ++_loads;
        var token = _lifetime.Token;
        _kept = null;
        ScriptProblem = null;
        DraftNotice = null;
        SetSteps([]);
        await _keeping;
        var files = await UsageFiles.FindAsync(_root, UsageOwner.Of(_root, Subject.Name, ViewPath, Subject.ControlType, _project), token);
        UsageScript? script = null;
        string? problem = null;
        try { script = await UsageScript.LoadAsync(files.Script, token); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException) { problem = exception.Message; }
        var draft = withDraft ? await _host.ReadUsageDraftAsync(files.Directory, token) : null;
        if (_disposed || load != _loads) return false;

        Files = files;
        ShowScript(script);
        _kept = Script;
        ScriptProblem = problem is null ? null : problem + " No video is made until you correct or delete the file and press Refresh, so that nothing in it is lost.";
        if (withDraft) _hasDraft = draft is not null;
        if (draft is not null && !draft.SaysTheSameAs(_kept))
        {
            ShowScript(draft);
            DraftNotice = "These are your changes from last time. No video was made of them yet.";
        }
        if (File.Exists(files.Video)) Play(files.Video, show: false);
        else StopPlaying();
        if (Voices.Count <= 3) await LoadVoicesAsync();
        return !_disposed && load == _loads;
    }

    /// <summary>Keeps changes to the script that no video was made of, for the next time this subject is shown.</summary>
    private void KeepDraft()
    {
        if (_kept is not { } kept) return;
        var script = Script;
        bool edited = !script.SaysTheSameAs(kept);
        if (!edited && !_hasDraft) return;
        _hasDraft = edited;
        _keeping = KeepAsync(_keeping, Files.Directory);

        async Task KeepAsync(Task former, string folder)
        {
            await former;
            try { await _host.KeepUsageDraftAsync(folder, edited ? script : null); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { Status = "Your changes to the steps could not be kept: " + exception.Message; }
        }
    }

    /// <summary>The file has <paramref name="script"/> now. What was changed since it was taken from the window is a draft.</summary>
    private void ScriptSaved(UsageScript script)
    {
        _kept = script;
        DraftNotice = null;
        KeepDraft();
    }

    private bool CanDiscardEdits() => !IsWorking;

    /// <summary>Goes back to the script the last video was made of.</summary>
    [RelayCommand(CanExecute = nameof(CanDiscardEdits))]
    private async Task DiscardEditsAsync()
    {
        if (!await LoadScriptAsync(withDraft: false)) return;
        KeepDraft();
        await RenderAsync(live: true);
    }

    [RelayCommand]
    private void OpenScript() => _host.OpenFile(Files.Script);

    private void ShowScript(UsageScript? script)
    {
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
        if (Subject.IsControl) Sample = script?.Sample is { Length: > 0 } sample ? sample : Subject.Sample ?? "";
        string voice = script?.Voice switch { null => WindowsVoice, "" => NoVoice, var name => name };
        if (!Voices.Contains(voice)) Voices.Add(voice);
        Voice = voice;
        SetSteps(script?.Steps ?? []);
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

    private bool CanMakeVideo() => HasView && HasSteps && !IsWorking && ScriptProblem is null;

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
            var script = Script;
            Status = "Reading the narration aloud…";
            var progress = new Progress<PreviewDemoStatus>(ShowProgress);
            var video = await UsageVideoMaker.PublishAsync(_client, view, script, files, _narrator, progress, cancel.Token);
            for (int index = 0; index < Steps.Count && index < video.Results.Count; index++) Steps[index].Problem = video.Results[index].Problem;
            ScriptSaved(script);
            Play(files.Video);
            int problems = video.Results.Count(result => result.Problem is not null);
            Status = problems > 0 ? $"The video is made, but {problems} of its steps could not be done. They say why."
                : video.VoiceProblem is { } silent ? "The video is made without a voice. " + silent
                : "Made " + files.Page;
            _messenger.Send(new UsagePublishedMessage(this, files.Directory, Subject.Name));
        }
        catch (OperationCanceledException) { Status = "The video was not made"; }
        catch (TimeoutException exception)
        {
            // The process that showed the view is gone with it.
            EndLive();
            _snapshot = null;
            Status = exception.Message + " Press Refresh to show the view again.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException) { Status = exception.Message; }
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
        try { Picture = SharedFile.ReadAllBytes(still); }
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
        if (_kept is { } kept && !Script.SaysTheSameAs(kept))
        {
            // What the user is writing is not replaced under their hands.
            if (File.Exists(Files.Video)) Play(Files.Video);
            DraftNotice = "The agent made a new video. The steps below are still yours, with changes it has not seen.";
            return;
        }
        if (!await LoadScriptAsync()) return;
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
        if (HasSteps && ScriptProblem is null)
        {
            await TryAsync(async () =>
            {
                var script = Script;
                await script.SaveAsync(Files.Script, _lifetime.Token);
                ScriptSaved(script);
            });
        }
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
