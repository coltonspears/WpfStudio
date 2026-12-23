using System.Diagnostics;
using System.IO;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;
using WpfStudio.Core.Wpf.Usage;

namespace WpfStudio.Runtime.Design;

/// <param name="Results">When each step is on screen, with the picture of its end and what kept it from being done.</param>
/// <param name="VoiceProblem">Why the video has no voice though its script asks for one, or null.</param>
public sealed record UsageVideo(string Path, double Seconds, IReadOnlyList<PreviewDemoStepResult> Results, string? VoiceProblem = null);

/// <summary>
/// Makes the video of a usage script from the view a preview shows: reads the narration into sound files, has the
/// preview play and record the steps, and puts the video, a picture of every step and the captions in their folder.
/// Everything is made aside first, so a recording that fails or is cancelled leaves the earlier files as they were.
/// </summary>
public static class UsageVideoMaker
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(150);
    /// <summary>How long a recording may stand still before its view counts as hung.</summary>
    private static readonly TimeSpan StandStill = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Makes everything that documents the view: keeps the script, its picture before anything is done, the video with its
    /// pictures and captions, and the page that shows them.
    /// </summary>
    /// <param name="view">The render the preview shows, untouched since.</param>
    public static async Task<UsageVideo> PublishAsync(IPreviewRpc preview, PreviewSnapshot view, UsageScript script, UsageFiles files, INarrator narrator,
        IProgress<PreviewDemoStatus>? progress = null, CancellationToken cancellationToken = default)
    {
        var control = await preview.DescribeDemoAsync(new(view.Version), cancellationToken).ConfigureAwait(false);
        var video = await MakeAsync(preview, view.Version, script, files, narrator, progress, cancellationToken).ConfigureAwait(false);
        // The script kept is that of the video there is, so it is only replaced along with it. From here on the files belong together, and cancelling is too late.
        await script.SaveAsync(files.Script, CancellationToken.None).ConfigureAwait(false);
        if (view.PngBytes is { Length: > 0 } picture) await File.WriteAllBytesAsync(files.Picture, picture, CancellationToken.None).ConfigureAwait(false);
        string? existing = File.Exists(files.Page) ? await SharedFile.ReadAllTextAsync(files.Page, CancellationToken.None).ConfigureAwait(false) : null;
        await File.WriteAllTextAsync(files.Page, UsagePage.Write(files, script, control.Available ? control : null, video.Results, video.Seconds, existing), CancellationToken.None).ConfigureAwait(false);
        return video;
    }

    /// <param name="version">The render the preview shows.</param>
    public static async Task<UsageVideo> MakeAsync(IPreviewRpc preview, long version, UsageScript script, UsageFiles files, INarrator narrator,
        IProgress<PreviewDemoStatus>? progress = null, CancellationToken cancellationToken = default)
    {
        string work = Directory.CreateTempSubdirectory("wpfstudio-usage-").FullName;
        try
        {
            var (steps, voiceProblem) = await Task.Run(() => Narrate(script, narrator, work, cancellationToken), cancellationToken).ConfigureAwait(false);
            string video = Path.Combine(work, "video.mp4");
            var status = await RecordAsync(preview, new(version, video, steps, script.Title, Captions: script.Captions, Dark: script.Dark, StillsDirectory: work), progress, cancellationToken).ConfigureAwait(false);
            var results = status.Results ?? [];

            Directory.CreateDirectory(files.Directory);
            File.Move(video, files.Video, overwrite: true);
            // Pictures of steps that an earlier, longer script had would be left over.
            for (int index = results.Count + 1; File.Exists(files.Still(index)); index++) File.Delete(files.Still(index));
            var kept = new List<PreviewDemoStepResult>();
            foreach (var result in results)
            {
                string still = files.Still(kept.Count + 1);
                if (result.StillPath is { } made && File.Exists(made)) File.Move(made, still, overwrite: true);
                kept.Add(result with { StillPath = File.Exists(still) ? still : null });
            }
            await File.WriteAllTextAsync(files.Captions, UsageCaptions.Write(script.Steps, kept), CancellationToken.None).ConfigureAwait(false);
            return new(files.Video, status.Seconds, kept, voiceProblem);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Starts a recording and waits for its end. Cancelling ends it and leaves no file.</summary>
    /// <exception cref="InvalidOperationException">The recording failed, with the reason.</exception>
    /// <exception cref="TimeoutException">The view stopped responding, and its process was ended.</exception>
    public static Task<PreviewDemoStatus> RecordAsync(IPreviewRpc preview, PreviewDemoRequest request, IProgress<PreviewDemoStatus>? progress, CancellationToken cancellationToken) =>
        RecordAsync(preview, request, progress, StandStill, cancellationToken);

    /// <param name="standStill">How long the recording may make no progress.</param>
    public static async Task<PreviewDemoStatus> RecordAsync(IPreviewRpc preview, PreviewDemoRequest request, IProgress<PreviewDemoStatus>? progress, TimeSpan standStill, CancellationToken cancellationToken)
    {
        var status = await preview.StartDemoAsync(request, cancellationToken).ConfigureAwait(false);
        long moved = Stopwatch.GetTimestamp();
        try
        {
            while (status.Stage == PreviewDemoStage.Recording)
            {
                progress?.Report(status);
                await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
                var now = await preview.GetDemoAsync(cancellationToken).ConfigureAwait(false);
                if (now.Seconds > status.Seconds) moved = Stopwatch.GetTimestamp();
                status = now;
                if (status.Stage != PreviewDemoStage.Recording || Stopwatch.GetElapsedTime(moved) < standStill) continue;
                // The view's own thread is stuck, so it cannot be asked to stop either.
                if (preview is IPreviewClient client) await client.StopAsync(CancellationToken.None).ConfigureAwait(false);
                throw new TimeoutException($"The view stopped responding{(status.Step > 0 ? $" at step {status.Step}" : "")} and was ended. A step may have opened a message box or a file dialog, which a video cannot answer.");
            }
        }
        catch (OperationCanceledException)
        {
            try { await preview.StopDemoAsync(keep: false, CancellationToken.None).ConfigureAwait(false); }
            // The preview process may be gone, and the recording with it.
            catch (Exception) { }
            throw;
        }
        progress?.Report(status);
        return status.Stage switch
        {
            PreviewDemoStage.Completed => status,
            PreviewDemoStage.None => throw new InvalidOperationException("The preview process ended during the recording."),
            _ => throw new InvalidOperationException(status.Error ?? "The recording failed.")
        };
    }

    private static (IReadOnlyList<PreviewDemoStep> Steps, string? Problem) Narrate(UsageScript script, INarrator narrator, string folder, CancellationToken cancellationToken)
    {
        // A script without a voice, or a step with a sound file of its own, needs nothing read.
        if (script.Voice == "") return (script.Steps, null);
        var steps = new List<PreviewDemoStep>();
        string? problem = null;
        foreach (var step in script.Steps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (problem is not null || step.Narration.Trim().Length == 0 || step.AudioPath is { Length: > 0 })
            {
                steps.Add(step);
                continue;
            }
            string sound = Path.Combine(folder, $"voice-{steps.Count + 1:00}.wav");
            try
            {
                narrator.Speak(step.Narration, script.Voice, sound);
                steps.Add(step with { AudioPath = sound });
            }
            catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException)
            {
                // The captions still tell the story, for as long as they take to read.
                problem = exception.Message;
                steps.Add(step);
            }
        }
        return (steps, problem);
    }
}
