using System.IO;
using WpfStudio.Contracts;
using WpfStudio.Core.Wpf.Usage;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Preview.Tests;

/// <summary>Needs a voice in Windows, which its Server editions may lack.</summary>
public sealed class VoiceFactAttribute : FactAttribute
{
    public VoiceFactAttribute()
    {
        if (new SpeechNarrator().Voices.Count == 0) Skip = "Windows has no voice installed.";
    }
}

/// <summary>A usage script made into its files, with a real preview.</summary>
[Collection("WPF preview")]
public sealed class UsageVideoMakerTests(PreviewFixture fixture) : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wpfstudio-usage").FullName;
    private static readonly UsageScript Script = new("A button", [new("Press it."), new("", PreviewDemoAction.Click, "Go"), new("", PreviewDemoAction.Click, "Nowhere")]);
    private UsageFiles Files => UsageFiles.For(_folder, "Button");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class Narrator(string? problem = null) : INarrator
    {
        public List<string> Spoken { get; } = [];
        public IReadOnlyList<NarratorVoice> Voices => [];

        public void Speak(string text, string? voice, string path)
        {
            if (problem is not null) throw new InvalidOperationException(problem);
            Spoken.Add(text);
            // Half a second of silence at 48 kHz.
            using var writer = new BinaryWriter(File.Create(path));
            writer.Write("RIFF"u8);
            writer.Write(48036);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(48000);
            writer.Write(96000);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(48000);
            writer.Write(new byte[48000]);
        }
    }

    private async Task<PreviewSnapshot> Render()
    {
        var snapshot = await fixture.Engine.RenderAsync(new("C:/preview/Button.xaml", "<Button xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Content='Go'/>", 1, 200, 80), default);
        Assert.True(snapshot.Success);
        return snapshot;
    }

    [VideoFact]
    public async Task TheVideoThePicturesAndTheCaptionsArePutInTheirFolder()
    {
        await Render();
        Directory.CreateDirectory(Files.Directory);
        // Left by an earlier script with more steps.
        await File.WriteAllTextAsync(Files.Still(4), "old");
        await File.WriteAllTextAsync(Files.Still(5), "old");
        var narrator = new Narrator();
        var made = await UsageVideoMaker.MakeAsync(fixture.Engine, 1, Script, Files, narrator);

        Assert.Equal(["Press it."], narrator.Spoken);
        Assert.Null(made.VoiceProblem);
        Assert.Equal(Files.Video, made.Path);
        Assert.Equal([null, null, "Nowhere: No element of the view has this name or text."], made.Results.Select(result => result.Problem));
        Assert.Equal(["Button.mp4", "Button.vtt", "step-01.png", "step-02.png", "step-03.png"], Directory.GetFiles(Files.Directory).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.StartsWith("WEBVTT\n\n00:00:00.400 --> ", await File.ReadAllTextAsync(Files.Captions), StringComparison.Ordinal);
    }

    [VideoFact]
    public async Task WithoutAVoiceTheVideoIsMadeWithItsCaptionsAlone()
    {
        await Render();
        var made = await UsageVideoMaker.MakeAsync(fixture.Engine, 1, Script, Files, new Narrator("No voice."));
        Assert.Equal("No voice.", made.VoiceProblem);
        Assert.True(File.Exists(Files.Video));
        var silent = new Narrator();
        Assert.Null((await UsageVideoMaker.MakeAsync(fixture.Engine, 1, Script with { Voice = "" }, Files, silent)).VoiceProblem);
        Assert.Empty(silent.Spoken);
    }

    [VideoFact]
    public async Task ACancelledVideoLeavesTheEarlierOneAndItsScript()
    {
        var view = await Render();
        await (Script with { Title = "Earlier" }).SaveAsync(Files.Script);
        await File.WriteAllTextAsync(Files.Video, "earlier");
        using var cancel = new CancellationTokenSource();
        var progress = new Watcher(status =>
        {
            if (status.Step == 1) cancel.Cancel();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => UsageVideoMaker.PublishAsync(fixture.Engine, view, Script, Files, new Narrator(), progress, cancel.Token));
        Assert.Equal("earlier", await File.ReadAllTextAsync(Files.Video));
        Assert.Equal("Earlier", (await UsageScript.LoadAsync(Files.Script))!.Title);
        Assert.False(File.Exists(Files.Page));
        Assert.Equal(PreviewDemoStage.Cancelled, (await fixture.Engine.GetDemoAsync(default)).Stage);

        await UsageVideoMaker.PublishAsync(fixture.Engine, await Render(), Script, Files, new Narrator());
        Assert.Equal(Script.Title, (await UsageScript.LoadAsync(Files.Script))!.Title);
        Assert.True(File.Exists(Files.Page));
    }

    private sealed class Watcher(Action<PreviewDemoStatus> action) : IProgress<PreviewDemoStatus>
    {
        public void Report(PreviewDemoStatus value) => action(value);
    }

    [VoiceFact]
    public void WindowsReadsTheNarrationIntoASoundFile()
    {
        var narrator = new SpeechNarrator();
        string path = Path.Combine(_folder, "voice.wav");
        narrator.Speak("Press the button. <b> & nothing else.", null, path);
        Assert.InRange(PreviewHost.Demo.Mp4Writer.ReadSound(path).Length, 48000, 48000 * 12);
        narrator.Speak("Again.", narrator.Voices[^1].Name, path);
        Assert.True(PreviewHost.Demo.Mp4Writer.ReadSound(path).Max() > 1000);
        Assert.Contains("Windows has no voice named 'Nobody'.", Assert.Throws<InvalidOperationException>(() => narrator.Speak("Hello.", "Nobody", path)).Message, StringComparison.Ordinal);
    }
}
