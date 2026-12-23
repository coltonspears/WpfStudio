using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WpfStudio.Contracts;
using WpfStudio.Core.Wpf.Usage;
using WpfStudio.PreviewHost.Demo;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Preview.Tests;

/// <summary>Needs the encoders of Windows Media Foundation, an optional feature of Windows Server and of the N editions.</summary>
public sealed class VideoFactAttribute : FactAttribute
{
    public VideoFactAttribute()
    {
        if (!NativeLibrary.TryLoad("mfreadwrite.dll", out _)) Skip = "Windows Media Foundation is not installed.";
    }
}

/// <summary>A control of a project, to be shown on a page of its own.</summary>
public sealed class RatingFixture : Control
{
    public static readonly DependencyProperty StarsProperty = DependencyProperty.Register(nameof(Stars), typeof(int), typeof(RatingFixture), new PropertyMetadata(1));

    public int Stars
    {
        get => (int)GetValue(StarsProperty);
        set => SetValue(StarsProperty, value);
    }
}

/// <summary>A command that takes a while: its result, a button called Later, comes a second and a half after the click.</summary>
public sealed class SlowFixture : Button
{
    protected override void OnClick()
    {
        base.OnClick();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            ((Panel)Parent).Children.Add(new Button { Name = "Later", Content = "Later" });
        };
        timer.Start();
    }
}

/// <summary>A list whose handler fails once something is selected.</summary>
public sealed class TouchyFixture : ListBox
{
    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        base.OnSelectionChanged(e);
        if (IsLoaded && SelectedIndex >= 0) throw new FormatException("Nobody asked.");
    }
}

/// <summary>A click that never comes back, as one that opens a message box does not in a video.</summary>
public sealed class HangingFixture : Button
{
    protected override void OnClick() => Thread.Sleep(TimeSpan.FromMinutes(2));
}

/// <summary>Usage videos: what a view offers to work with, the steps played in it, and the file that comes out.</summary>
[Collection("WPF preview")]
public sealed class PreviewDemoTests(PreviewFixture fixture) : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wpfstudio-demo").FullName;
    private const string Markup = """
        <StackPanel xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Name='Root' Margin='16'>
          <TextBlock Text='Name'/>
          <TextBox Name='CustomerBox'/>
          <CheckBox Content='Send a _receipt'/>
          <ComboBox Name='Size' SelectedIndex='0'><ComboBoxItem>Small</ComboBoxItem><ComboBoxItem>Medium</ComboBoxItem><ComboBoxItem>Large</ComboBoxItem></ComboBox>
          <Slider Name='Amount' Maximum='10'/>
          <Expander Name='More' Header='More options'><TextBlock Name='Inside' Text='{Binding Text, ElementName=CustomerBox}'/></Expander>
          <Button Name='Off' IsEnabled='False'>Archive</Button>
          <Button>Save</Button>
          <Button>Save</Button>
        </StackPanel>
        """;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private async Task<PreviewSnapshot> Render()
    {
        var snapshot = await fixture.Engine.RenderAsync(new("C:/preview/Demo.xaml", Markup, 1, 360, 300), default);
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Diagnostics.Select(diagnostic => diagnostic.Message)));
        return snapshot;
    }

    private async Task<PreviewDemoStatus> Record(params PreviewDemoStep[] steps)
    {
        await Render();
        var status = await fixture.Engine.StartDemoAsync(new(1, Path.Combine(_folder, "demo.mp4"), steps, "Order form", 640, 360, 20, StillsDirectory: _folder), default);
        // A busy machine takes several times as long to draw the frames, so only a recording that stands still has failed.
        var progress = System.Diagnostics.Stopwatch.StartNew();
        while (status.Stage == PreviewDemoStage.Recording && progress.Elapsed < TimeSpan.FromSeconds(30))
        {
            await Task.Delay(50);
            var now = await fixture.Engine.GetDemoAsync(default);
            if (now.Seconds > status.Seconds) progress.Restart();
            status = now;
        }
        if (status.Stage != PreviewDemoStage.Recording) return status;
        // The engine is shared: a recording left running would fail the tests after this one instead.
        await fixture.Engine.StopDemoAsync(keep: false, default);
        throw new TimeoutException($"The recording stood still for 30 seconds at step {status.Step}, {status.Seconds:0.0} s into the video.");
    }

    private async Task<string> Value(string name, string property)
    {
        var snapshot = await fixture.Engine.CaptureAsync(new(1), default);
        var inspection = await fixture.Engine.InspectAsync(new(1, snapshot.Nodes.First(node => node.Name == name).Id), default);
        return Assert.Single(inspection.Properties, candidate => candidate.Name == property).Value;
    }

    [VideoFact]
    public async Task TheViewOfASamplePageIsTheControlOnIt()
    {
        const string Namespace = "WpfStudio.Preview.Tests;assembly=WpfStudio.Preview.Tests";
        Assert.True((await fixture.Engine.RenderAsync(new("C:/preview/RatingFixture.sample.xaml", UsageMarkup.Page("<c:RatingFixture Name='Rating' Width='80' Height='20' Stars='2' />", Namespace), 1, 300, 200), default)).Success);
        var description = await fixture.Engine.DescribeDemoAsync(new(1), default);
        Assert.Equal(typeof(RatingFixture).FullName, description.ViewType);
        Assert.Equal(("Stars", "int", "2"), (description.Properties![0].Name, description.Properties[0].Type, description.Properties[0].Value));
        var made = await UsageVideoMaker.RecordAsync(fixture.Engine, new(1, Path.Combine(_folder, "rating.mp4"), [new("", PreviewDemoAction.Set, "view", "Stars", "4")], "Rating", 320, 240, 10), null, default);
        Assert.Null(Assert.Single(made.Results!).Problem);
        Assert.Equal("4", await Value("Rating", "Stars"));

        // A view that contains the control is not the control.
        Assert.True((await fixture.Engine.RenderAsync(new("C:/preview/View.xaml",
            $"<UserControl xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:c='clr-namespace:{Namespace}'><c:RatingFixture /></UserControl>", 1, 300, 200), default)).Success);
        Assert.Null((await fixture.Engine.DescribeDemoAsync(new(1), default)).Properties);
    }

    [Fact]
    public async Task AViewIsDescribedByTheNamesAndActionsOfWhatCanBeUsedInIt()
    {
        await Render();
        var description = await fixture.Engine.DescribeDemoAsync(new(1), default);
        Assert.True(description.Available, description.Error);
        var targets = description.Targets!.ToDictionary(target => target.Name);
        Assert.Equal([PreviewDemoAction.Type], targets["CustomerBox"].Actions);
        Assert.Equal(("CheckBox", "not checked"), (targets["Send a receipt"].Type, targets["Send a receipt"].State));
        Assert.Equal(["Small", "Medium", "Large"], targets["Size"].Options!);
        Assert.Equal("selected: Small", targets["Size"].State);
        Assert.Equal("0 of 0 to 10", targets["Amount"].State);
        Assert.Equal("collapsed", targets["More"].State);
        Assert.Equal("disabled", targets["Off"].State);
        // Two alike are told apart by their position, and the parts of a control are left out.
        Assert.Contains("Save", targets.Keys);
        Assert.Contains("Button#3", targets.Keys);
        Assert.DoesNotContain(targets.Values, target => target.Type is "ToggleButton" or "RepeatButton" or "Thumb");
    }

    [VideoFact]
    public async Task TheStepsAreDoneInTheViewAndWrittenToAVideo()
    {
        var status = await Record(
            new("Every order starts with a name.", PreviewDemoAction.Type, "CustomerBox", Value: "Ada"),
            new("", PreviewDemoAction.Click, "Send a receipt"),
            new("", PreviewDemoAction.Select, "Size", Value: "Large"),
            new("", PreviewDemoAction.Set, "Amount", "Value", "7"),
            new("", PreviewDemoAction.Expand, "More options"),
            new("", PreviewDemoAction.Point, "Save#2"));

        Assert.True(status.Stage == PreviewDemoStage.Completed, status.Error);
        Assert.Equal(6, status.Results!.Count);
        Assert.All(status.Results, result => Assert.Null(result.Problem));
        Assert.All(status.Results, result => Assert.True(File.Exists(result.StillPath)));
        Assert.Equal("Ada", await Value("CustomerBox", "Text"));
        Assert.Equal("2", await Value("Size", "SelectedIndex"));
        Assert.Equal("False", await Value("Size", "IsDropDownOpen"));
        Assert.Equal("7", await Value("Amount", "Value"));
        Assert.Equal("True", await Value("More", "IsExpanded"));
        Assert.Equal("Ada", await Value("Inside", "Text"));

        // The narration without a voice stays up for as long as it takes to read, and the steps follow each other.
        Assert.True(status.Results[0].End - status.Results[0].Start > 2.5);
        Assert.All(status.Results.Zip(status.Results.Skip(1)), pair => Assert.Equal(pair.First.End, pair.Second.Start, 3));
        var (duration, tracks) = Movie(status.VideoPath!);
        Assert.InRange(duration, status.Seconds - 0.1, status.Seconds + 0.1);
        Assert.Equal(["vide"], tracks);
    }

    [VideoFact]
    public async Task NarrationIsHeardAndDecidesHowLongAStepTakes()
    {
        string sound = Path.Combine(_folder, "voice.wav");
        WriteTone(sound, seconds: 3);
        var status = await Record(new PreviewDemoStep("Three seconds of it.", AudioPath: sound), new("", PreviewDemoAction.Click, "Save"));

        Assert.True(status.Stage == PreviewDemoStage.Completed, status.Error);
        Assert.InRange(status.Results![0].End - status.Results[0].Start, 3.3, 3.8);
        var (duration, tracks) = Movie(status.VideoPath!);
        Assert.InRange(duration, status.Seconds - 0.1, status.Seconds + 0.1);
        Assert.Equal(["vide", "soun"], tracks);
    }

    [VideoFact]
    public async Task AStepThatCannotBeDoneSaysWhyAndTheOthersGoOn()
    {
        var status = await Record(
            new("", PreviewDemoAction.Click, "Missing"),
            new("", PreviewDemoAction.Click, "Archive"),
            new("", PreviewDemoAction.Select, "Size", Value: "Huge"),
            new("", PreviewDemoAction.Set, "Amount", "Volume", "3"),
            new("", PreviewDemoAction.Type, "CustomerBox", Value: "Grace"));

        Assert.True(status.Stage == PreviewDemoStage.Completed, status.Error);
        Assert.Equal([
            "Missing: No element of the view has this name or text.",
            "Archive: It is disabled.",
            "Size: It has no item 'Huge'. Its items are: Small, Medium, Large.",
            "Amount: Slider has no property Volume.",
            null], status.Results!.Select(result => result.Problem));
        Assert.Equal("Grace", await Value("CustomerBox", "Text"));
    }

    private const string Fixtures = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:c='clr-namespace:WpfStudio.Preview.Tests;assembly=WpfStudio.Preview.Tests'";

    private async Task<PreviewDemoStatus> RecordFixture(string content, params PreviewDemoStep[] steps)
    {
        var snapshot = await fixture.Engine.RenderAsync(new("C:/preview/Fixtures.xaml", $"<StackPanel {Fixtures}>{content}</StackPanel>", 1, 300, 200), default);
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Diagnostics.Select(diagnostic => diagnostic.Message)));
        string path = Path.Combine(_folder, "fixture.mp4");
        var status = await UsageVideoMaker.RecordAsync(fixture.Engine, new(1, path, steps, "Fixture", 320, 240, 10), null, default);
        // Completed means that nothing holds the file any more.
        File.Move(path, Path.Combine(_folder, "moved.mp4"));
        return status;
    }

    [VideoFact]
    public async Task WhatACommandDoesLaterIsWaitedForAndCanBeUsed()
    {
        var status = await RecordFixture("<c:SlowFixture Content='Load' />", new("", PreviewDemoAction.Click, "Load"), new("", PreviewDemoAction.Click, "Later"));
        Assert.All(status.Results!, result => Assert.Null(result.Problem));
        // The second step began before its button was there.
        Assert.True(status.Results![1].End - status.Results[1].Start < 5);
    }

    [VideoFact]
    public async Task AHandlerThatFailsEndsItsStepOnly()
    {
        var status = await RecordFixture("<c:TouchyFixture Name='List'><ListBoxItem>One</ListBoxItem><ListBoxItem>Two</ListBoxItem></c:TouchyFixture><Button Content='Save' />",
            new("", PreviewDemoAction.Select, "List", Value: "Two"), new("", PreviewDemoAction.Click, "Save"));
        Assert.Equal(["List: Its handler failed: Nobody asked.", null], status.Results!.Select(result => result.Problem));
    }

    [VideoFact]
    public async Task AViewThatHangsEndsTheRecordingAndTheNextOneWorks()
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        PreviewRequest View(long version) => new("C:/preview/Hanging.xaml", $"<StackPanel {Fixtures}><c:HangingFixture Content='Open' /></StackPanel>", version, 300, 200) { AssemblyPath = typeof(HangingFixture).Assembly.Location, ProjectDirectory = AppContext.BaseDirectory, ApplicationResourcePath = null };
        var snapshot = await client.RenderAsync(View(1));
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Diagnostics.Select(diagnostic => diagnostic.Message)));
        string path = Path.Combine(_folder, "hanging.mp4");
        var problem = await Assert.ThrowsAsync<TimeoutException>(() => UsageVideoMaker.RecordAsync(client,
            new(1, path, [new("", PreviewDemoAction.Click, "Open")], "Hanging", 320, 240, 10), null, TimeSpan.FromSeconds(5), default));
        Assert.Contains("at step 1", problem.Message, StringComparison.Ordinal);

        Assert.True((await client.RenderAsync(View(2))).Success);
        var status = await UsageVideoMaker.RecordAsync(client, new(2, path, [new("", PreviewDemoAction.Point, "Open")], "Hanging", 320, 240, 10), null, default);
        Assert.Null(Assert.Single(status.Results!).Problem);
    }

    [VideoFact]
    public async Task ACancelledRecordingLeavesNoFileAndANewRenderEndsOne()
    {
        await Render();
        string path = Path.Combine(_folder, "cancelled.mp4");
        var request = new PreviewDemoRequest(1, path, [new("", Hold: 30)], Width: 640, Height: 360);
        Assert.Equal(PreviewDemoStage.Recording, (await fixture.Engine.StartDemoAsync(request, default)).Stage);
        Assert.Equal("The view is being recorded already.", (await fixture.Engine.StartDemoAsync(request, default)).Error);
        Assert.Equal(PreviewDemoStage.Cancelled, (await fixture.Engine.StopDemoAsync(keep: false, default)).Stage);
        Assert.False(File.Exists(path));

        // A view that keeps moving is looked at in every frame, so its loss is noticed at once.
        await fixture.Engine.StartDemoAsync(request with { Live = true }, default);
        await Render();
        var status = await fixture.Engine.StopDemoAsync(keep: true, default);
        Assert.Equal((PreviewDemoStage.Failed, "The view was closed or drawn again during the recording."), (status.Stage, status.Error));
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(300, 240, 30, "A video is 320 to 1920 pixels wide and 240 to 1200 high, both even.")]
    [InlineData(641, 360, 30, "A video is 320 to 1920 pixels wide and 240 to 1200 high, both even.")]
    [InlineData(640, 360, 5, "A video has 10 to 60 frames a second.")]
    public async Task AVideoThatCannotBeMadeIsRefused(int width, int height, int rate, string problem)
    {
        await Render();
        var status = await fixture.Engine.StartDemoAsync(new(1, Path.Combine(_folder, "demo.mp4"), [new()], null, width, height, rate), default);
        Assert.Equal((PreviewDemoStage.Failed, problem), (status.Stage, status.Error));
        Assert.Equal("The preview changed or is unavailable. Render the view again.", (await fixture.Engine.StartDemoAsync(new(9, "C:/x.mp4", [new()]), default)).Error);
    }

    [VideoFact]
    public async Task AVideoIsRecordedThroughTheClientInAProcessOfItsOwn()
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        Assert.True((await client.RenderAsync(new("C:/preview/Demo.xaml", Markup, 1, 360, 300))).Success);
        string path = Path.Combine(_folder, "client.mp4");
        var status = await client.StartDemoAsync(new(1, path, [new("", PreviewDemoAction.Click, "Save")], Width: 640, Height: 360));
        Assert.True(status.Stage == PreviewDemoStage.Recording, status.Error);
        while (status.Stage == PreviewDemoStage.Recording)
        {
            await Task.Delay(50);
            status = await client.GetDemoAsync();
        }
        Assert.True(status.Stage == PreviewDemoStage.Completed, status.Error);
        Assert.InRange(Movie(path).Duration, status.Seconds - 0.1, status.Seconds + 0.1);
    }

    [Fact]
    public void CaptionsAreSplitWhereASentenceEndsAndTakeTheirShareOfTheTime()
    {
        const string Narration = "Pick a size first. The price below follows at once, so nobody has to guess what a large one costs. When it is right, press Save to put the order in the list.";
        var lines = PreviewDemoCaptions.Split(Narration);
        Assert.Equal(["Pick a size first. The price below follows at once, so nobody has to guess what a large one costs.",
            "When it is right, press Save to put the order in the list."], lines.Select(line => line.Text));
        Assert.Equal((0, lines[0].To, 1), (lines[0].From, lines[1].From, Math.Round(lines[1].To, 6)));
        Assert.Empty(PreviewDemoCaptions.Split("  "));
        Assert.All(PreviewDemoCaptions.Split(string.Join(" ", Enumerable.Repeat("word", 200))), line => Assert.True(line.Text.Length <= 110));
        Assert.Equal(new string('x', 250), string.Concat(PreviewDemoCaptions.Split(new string('x', 250)).Select(line => line.Text)));
    }

    [Theory]
    [InlineData(1, 22050)]
    [InlineData(2, 48000)]
    public void AVoiceIsReadAsOneChannelAtTheRateOfTheVideo(int channels, int rate)
    {
        string path = Path.Combine(_folder, "tone.wav");
        WriteTone(path, 1, channels, rate);
        short[] sound = Mp4Writer.ReadSound(path);
        Assert.InRange(sound.Length, Mp4Writer.SampleRate - 5, Mp4Writer.SampleRate);
        Assert.InRange(sound.Max(), (short)7800, (short)8000);
        File.WriteAllText(path, "not a sound");
        Assert.Throws<InvalidDataException>(() => Mp4Writer.ReadSound(path));
    }

    private static void WriteTone(string path, int seconds, int channels = 1, int rate = 22050)
    {
        using var writer = new BinaryWriter(File.Create(path));
        int bytes = seconds * rate * channels * 2;
        writer.Write("RIFF"u8);
        writer.Write(36 + bytes);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(rate);
        writer.Write(rate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(bytes);
        for (int index = 0; index < seconds * rate; index++)
            for (int channel = 0; channel < channels; channel++)
                writer.Write((short)(8000 * Math.Sin(2 * Math.PI * 440 * index / rate)));
    }

    /// <summary>What an MP4 file says about itself: its length in seconds and the kinds of its tracks.</summary>
    private static (double Duration, string[] Tracks) Movie(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        int header = bytes.AsSpan().IndexOf("mvhd"u8);
        Assert.True(header > 0, "The file has no header, so it was not finished.");
        var fields = bytes.AsSpan(header + 4);
        bool isLong = fields[0] == 1;
        uint scale = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(fields[(isLong ? 20 : 12)..]);
        double length = isLong ? System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(fields[24..]) : System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(fields[16..]);
        var tracks = new List<string>();
        for (int at = 0; bytes.AsSpan(at).IndexOf("hdlr"u8) is >= 0 and var next; at += next + 4)
            tracks.Add(System.Text.Encoding.ASCII.GetString(bytes, at + next + 12, 4));
        // Windows adds a list of tags, which has a handler of its own.
        return (length / scale, [.. tracks.Where(kind => kind is "vide" or "soun")]);
    }
}
