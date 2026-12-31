using System.Buffers.Binary;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using WpfStudio.Contracts;
using WpfStudio.PreviewHost;

namespace WpfStudio.Preview.Tests;

/// <summary>What the picture of a render costs, and what is left out of a render because nobody sees it.</summary>
[Collection("WPF preview")]
public sealed class PreviewPictureTests(PreviewFixture fixture) : IDisposable
{
    private const string Namespaces = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";
    private readonly TimeSpan _costly = fixture.Engine.CostlyPicture;
    private long _version = 7000;
    private PreviewEngine Engine => fixture.Engine;

    public void Dispose() => Engine.CostlyPicture = _costly;

    private async Task<PreviewSnapshot> Render(double scale, string path = "C:/preview/Picture.xaml", int size = 80)
    {
        var snapshot = await Engine.RenderAsync(new(path, $"<Grid {Namespaces}><Button Width='{size}' Height='40'>Save</Button></Grid>", ++_version, 401, 299, PictureScale: scale), default);
        Assert.True(snapshot.Success, snapshot.Status);
        // Whatever the picture's size, the artboard keeps its own, which clicks and outlines are measured in.
        Assert.Equal((401, 299), (snapshot.PixelWidth, snapshot.PixelHeight));
        return snapshot;
    }

    private static (int Width, int Height) Size(byte[]? png) =>
        (BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)));

    [Fact]
    public async Task ACostlyPictureIsDrawnAtTheSizeItIsShownAtOnceItsCostIsKnown()
    {
        Engine.CostlyPicture = TimeSpan.Zero;
        var first = await Render(0.5, "C:/preview/Costly.xaml");
        Assert.Equal(1, first.PictureScale);
        Assert.Equal((401, 299), Size(first.PngBytes));

        var second = await Render(0.5, "C:/preview/Costly.xaml", size: 90);
        Assert.Equal(0.5, second.PictureScale);
        Assert.Equal((200, 150), Size(second.PngBytes));

        // Another view starts over, and one shown at its own size or larger is never drawn larger than it is.
        Assert.Equal(1, (await Render(0.5, "C:/preview/Another.xaml")).PictureScale);
        Assert.Equal((401, 299), Size((await Render(3, "C:/preview/Another.xaml", size: 90)).PngBytes));
    }

    [Fact]
    public async Task APictureThatIsQuickToDrawKeepsItsSize()
    {
        Engine.CostlyPicture = TimeSpan.FromMinutes(1);
        await Render(0.5);
        var second = await Render(0.5, size: 90);
        Assert.Equal(1, second.PictureScale);
        Assert.Equal((401, 299), Size(second.PngBytes));
    }

    [Fact]
    public async Task ALargerPictureOfTheSameViewComesWithoutARender()
    {
        Engine.CostlyPicture = TimeSpan.Zero;
        await Render(0.25);
        var small = await Render(0.25, size: 90);
        Assert.Equal((100, 75), Size(small.PngBytes));

        var larger = await Engine.GetPictureAsync(new(small.Version, 0.75), default);
        Assert.Equal((small.Version, 0.75), (larger.Version, larger.PictureScale));
        Assert.Equal((301, 224), Size(larger.PngBytes));
        var whole = await Engine.GetPictureAsync(new(small.Version, 1), default);
        Assert.Equal((401, 299), Size(whole.PngBytes));
        Assert.NotNull((await Engine.InspectAsync(new(small.Version, small.Nodes[0].Id), default)).Node);

        // Later pictures of the view have the size that was asked for last.
        Assert.Equal((401, 299), Size((await Engine.CaptureAsync(new(small.Version), default)).PngBytes));
        Assert.Null((await Engine.GetPictureAsync(new(small.Version - 1, 1), default)).PngBytes);
    }

    [Fact]
    public async Task AnEditThatChangesNothingAnswersWithTheLargerPicture()
    {
        Engine.CostlyPicture = TimeSpan.Zero;
        string text = $"<Grid {Namespaces}/>";
        PreviewRequest Next(string content) => new("C:/preview/Kept.xaml", content, ++_version, 400, 300, ReuseUnchanged: true, PictureScale: 0.5);
        await Engine.RenderAsync(Next(text) with { ReuseUnchanged = false }, default);
        var small = await Engine.RenderAsync(Next(text) with { ReuseUnchanged = false }, default);
        Assert.Equal(0.5, small.PictureScale);
        var whole = await Engine.GetPictureAsync(new(small.Version, 1), default);
        var kept = await Engine.RenderAsync(Next(text + "\n"), default);
        Assert.Equal(small.Nodes.Select(node => node.Id), kept.Nodes.Select(node => node.Id));
        Assert.Equal((whole.PngBytes, 1.0), (kept.PngBytes, kept.PictureScale));
    }

    [Theory]
    [InlineData("Grid")]
    [InlineData("Window")]
    public async Task TheHiddenWindowOfTheViewIsNotDrawnOnTheGraphicsCard(string root)
    {
        var snapshot = await Engine.RenderAsync(new("C:/preview/Hidden.xaml", $"<{root} {Namespaces}><Border x:Name='Hidden'/></{root}>", ++_version, 400, 300), default);
        Assert.True(snapshot.Success, snapshot.Status);
        fixture.OnDispatcher(() =>
        {
            var source = Assert.Single(PresentationSource.CurrentSources.OfType<HwndSource>(), candidate => Contains(candidate.RootVisual, "Hidden"));
            Assert.Equal(RenderMode.SoftwareOnly, source.CompositionTarget!.RenderMode);
            return true;
        });

        static bool Contains(DependencyObject? visual, string name) => visual is not null && (visual is FrameworkElement element && element.Name == name
            || Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(visual)).Any(index => Contains(VisualTreeHelper.GetChild(visual, index), name)));
    }

    [Fact]
    public void BindingMessagesDoNotGoToTheDebuggerOutputWhileTheyAreCollected()
    {
        if (Debugger.IsAttached) return;
        fixture.OnDispatcher(() =>
        {
            var listeners = PresentationTraceSources.DataBindingSource.Listeners;
            Assert.Empty(listeners.OfType<DefaultTraceListener>());
            var debuggerOutput = new DefaultTraceListener();
            listeners.Add(debuggerOutput);
            try
            {
                using (var log = new PreviewDiagnosticLog())
                {
                    log.StartBindingTrace();
                    Assert.DoesNotContain(debuggerOutput, listeners.Cast<TraceListener>());
                }
                Assert.Contains(debuggerOutput, listeners.Cast<TraceListener>());
            }
            finally
            {
                listeners.Remove(debuggerOutput);
            }
            return true;
        });
    }
}
