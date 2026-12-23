using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Design;

namespace WpfStudio.App.Features.Showcase;

/// <summary>Pictures of the view as it looks now, and a recording of the user using it.</summary>
public sealed partial class ShowcaseViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWorking), nameof(RecordingLabel))]
    [NotifyCanExecuteChangedFor(nameof(MakeVideoCommand), nameof(ToggleRecordingCommand), nameof(DraftStepsCommand), nameof(UseRecordedStepsCommand), nameof(RefreshCommand), nameof(DiscardEditsCommand))]
    public partial bool IsRecording { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecordingLabel))]
    public partial double RecordedSeconds { get; private set; }

    public string RecordingLabel => IsRecording ? "Stop " + TimeSpan.FromSeconds(RecordedSeconds).ToString(@"m\:ss", System.Globalization.CultureInfo.InvariantCulture) : "Record";

    /// <summary>The view with what the user has done in it.</summary>
    private async Task<byte[]?> TakePictureAsync()
    {
        if (_snapshot is not { } shown) return null;
        var snapshot = await _client.CaptureAsync(new(shown.Version), _lifetime.Token);
        if (snapshot is { Success: true, PngBytes.Length: > 0 }) return snapshot.PngBytes;
        Status = snapshot.Status ?? "The view cannot be photographed now. Refresh it and try again.";
        return null;
    }

    [RelayCommand(CanExecute = nameof(HasView))]
    private Task CopyPictureAsync() => TryAsync(async () =>
    {
        if (await TakePictureAsync() is not { } picture) return;
        Status = _host.CopyPicture(picture) ? "The picture is on the clipboard" : "Another program holds the clipboard. Try again.";
    });

    [RelayCommand(CanExecute = nameof(HasView))]
    private Task SavePictureAsync() => TryAsync(async () =>
    {
        // Taken before the dialog opens: what is asked for is the view as it looks now.
        if (await TakePictureAsync() is not { } picture || await _host.PickPictureFileAsync(Subject.Name + ".png") is not { } path) return;
        await File.WriteAllBytesAsync(path, picture, _lifetime.Token);
        Status = "Saved " + path;
    });

    private bool CanToggleRecording() => IsRecording || HasView && Session is not null && !IsMakingVideo;

    /// <summary>Records what the user does in the view, until pressed again. What was done can become the steps of a script.</summary>
    [RelayCommand(CanExecute = nameof(CanToggleRecording), AllowConcurrentExecutions = true)]
    private async Task ToggleRecordingAsync()
    {
        if (IsRecording)
        {
            await TryAsync(() => _client.StopDemoAsync(keep: true, _lifetime.Token));
            return;
        }
        var files = Files;
        string work = Directory.CreateTempSubdirectory("wpfstudio-recording-").FullName;
        ShowsVideo = false;
        IsRecording = true;
        RecordedSeconds = 0;
        Status = "Recording. Use the view, then press Stop.";
        try
        {
            string video = Path.Combine(work, "video.mp4");
            var progress = new Progress<PreviewDemoStatus>(status => RecordedSeconds = status.Seconds);
            var made = await UsageVideoMaker.RecordAsync(_client, new(_snapshot!.Version, video, [], Title, Captions: false, Dark: Dark, Live: true), progress, _lifetime.Token);
            Directory.CreateDirectory(files.Directory);
            File.Move(video, files.Recording, overwrite: true);
            _recordedSteps = made.Recorded ?? [];
            UseRecordedStepsCommand.NotifyCanExecuteChanged();
            Play(files.Recording);
            Status = _recordedSteps.Count == 0 ? "Saved " + files.Recording : $"Saved {files.Recording}. Use its {_recordedSteps.Count} steps to make a narrated video.";
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException) { Status = exception.Message; }
        finally
        {
            IsRecording = false;
            DeleteFolder(work);
        }
    }

    private IReadOnlyList<PreviewDemoStep> _recordedSteps = [];
    private bool CanUseRecordedSteps() => _recordedSteps.Count > 0 && !IsWorking;

    /// <summary>Makes what the user did in the recording the steps of the script, to be put into words.</summary>
    [RelayCommand(CanExecute = nameof(CanUseRecordedSteps))]
    private void UseRecordedSteps()
    {
        SetSteps(_recordedSteps);
        Status = "These are the steps you recorded. Write what is said with each, or let the agent do it.";
    }

    private async Task TryAsync(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException) { Status = exception.Message; }
    }

    private static void DeleteFolder(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }
}
