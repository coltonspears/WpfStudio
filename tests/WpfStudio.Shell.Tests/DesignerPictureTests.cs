using System.Diagnostics;
using WpfStudio.App.Features.Designer;
using WpfStudio.Contracts;

namespace WpfStudio.Shell.Tests;

/// <summary>What live preview asks of the host, when it asks, and how large a picture it asks for.</summary>
public sealed partial class DesignerTests
{
    /// <summary>A 1000 × 600 view whose picture the host draws at the size it is asked for. Its elements stay the same while <paramref name="elements"/> does.</summary>
    private static PreviewSnapshot Scaled(PreviewRequest request, Func<string>? elements = null) => new(request.Version, true, [(byte)request.Version], 1000, 600,
        [Node() with { Id = elements?.Invoke() ?? "root-" + request.Version }], [], PictureScale: request.PictureScale);

    private static async Task Until(Func<bool> condition, string what)
    {
        for (var watch = Stopwatch.StartNew(); !condition(); await Task.Delay(5))
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), "Timed out waiting for " + what);
    }

    [Fact]
    public async Task TypingLetsTheHostKeepTheViewAndRefreshDoesNot()
    {
        var client = new FakePreview();
        await using var model = new DesignerViewModel(client, new InlineDispatcher());
        var document = Document("view.xaml");
        await model.OpenAsync(document);
        Assert.False(client.Requests[^1].ReuseUnchanged);
        document.Content = "<TextBlock  Text=\"Hello\" />";
        await Until(() => client.Requests.Count == 2 && model.IsCurrent, "the live render");
        Assert.True(client.Requests[^1].ReuseUnchanged);
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.False(client.Requests[^1].ReuseUnchanged);
    }

    [Fact]
    public async Task AnAnswerForMovedTextKeepsTheSelectionAndNavigatesToTheNewLine()
    {
        var client = new FakePreview();
        await using var model = new DesignerViewModel(client, new InlineDispatcher());
        var document = Document("view.xaml");
        client.Render = request => Task.FromResult(Snapshot(request.Version, source: new(document.Path, document.Content.IndexOf('<'), 5, document.Content.Count(c => c == '\n') + 1, 1)));
        await model.OpenAsync(document);
        model.SelectSource(document.Path, 0);
        Assert.NotNull(model.SelectedNode);
        document.Content = "\n\n" + document.Content;
        await Until(() => client.Requests.Count == 2 && model.IsCurrent, "the live render");
        Assert.NotNull(model.SelectedNode);
        SourceLocation? destination = null;
        model.SourceRequested += value => destination = value;
        model.GoToSourceCommand.Execute(null);
        Assert.Equal((2, 3), (destination!.Start, destination.Line));
    }

    [Fact]
    public async Task ThePictureIsAskedForAtTheSizeTheScreenShowsIt()
    {
        var client = new FakePreview { Render = request => Task.FromResult(Scaled(request)) };
        await using var model = new DesignerViewModel(client, new InlineDispatcher()) { AutoRefresh = false };
        // Nothing shows the canvas yet, as when a test or a tool uses the designer.
        Assert.Equal(1, model.Canvas.PictureScale);
        await model.OpenAsync(Document("view.xaml"));
        Assert.Equal(1, client.Requests[^1].PictureScale);

        model.Canvas.ViewportHeight = 2000;
        model.Canvas.ViewportWidth = 572;
        Assert.Equal(0.5, model.Canvas.Zoom, 3);
        Assert.Equal(0.5, model.Canvas.PictureScale, 3);
        model.Canvas.PixelsPerUnit = 1.5;
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(0.75, client.Requests[^1].PictureScale, 3);
        // The artboard has its own size whatever the picture's.
        Assert.Equal((1000, 600), (model.Canvas.ArtboardWidth, model.Canvas.ArtboardHeight));
        Assert.Equal((1000, 600), (model.InteractionWidth, model.InteractionHeight));
        model.Canvas.Zoom = 3;
        Assert.Equal(1, model.Canvas.PictureScale);
    }

    [Fact]
    public async Task ZoomingInAsksOnceForALargerPictureAndZoomingOutForNone()
    {
        var client = new FakePreview
        {
            Render = request => Task.FromResult(Scaled(request)),
            Picture = request => Task.FromResult(new PreviewPicture(request.Version, [77], request.PictureScale))
        };
        await using var model = new DesignerViewModel(client, new InlineDispatcher()) { AutoRefresh = false };
        model.Canvas.ViewportWidth = 800;
        model.Canvas.Zoom = 0.5;
        await model.OpenAsync(Document("view.xaml"));
        var small = model.DisplayImage;
        model.Canvas.Zoom = 0.4;
        model.Canvas.Zoom = 0.6;
        model.Canvas.Zoom = 0.7;
        model.Canvas.Zoom = 0.8;
        await Until(() => model.SharperImage is not null, "the larger picture");
        Assert.Equal(new byte[] { 77 }, model.SharperImage);
        // It is the same view, so what is drawn over it and a drag in progress stay.
        Assert.Same(small, model.DisplayImage);
        Assert.Single(client.Requests);
        await Task.Delay(250);
        Assert.Equal([new PreviewPictureRequest(client.Requests[0].Version, 0.8)], client.Pictures);
        model.Canvas.Zoom = 0.5;
        await Task.Delay(250);
        Assert.Single(client.Pictures);
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Null(model.SharperImage);
    }

    [Fact]
    public async Task ALargerPictureOfTheViewBeforeAnEditIsNotShown()
    {
        var picture = new TaskCompletionSource<PreviewPicture>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakePreview { Render = request => Task.FromResult(Scaled(request)), Picture = _ => picture.Task };
        await using var model = new DesignerViewModel(client, new InlineDispatcher()) { AutoRefresh = false };
        model.Canvas.ViewportWidth = 800;
        model.Canvas.Zoom = 0.5;
        var document = Document("view.xaml");
        await model.OpenAsync(document);
        model.Canvas.Zoom = 1;
        await Until(() => client.Pictures.Count == 1, "the request for a larger picture");
        document.Content = "<Grid />";
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(1, client.Requests[^1].PictureScale);
        picture.SetResult(new(client.Pictures[0].Version, [77], 1));
        await Task.Delay(100);
        Assert.Null(model.SharperImage);
    }

    [Fact]
    public async Task AViewThatRendersQuicklyIsRenderedSoonerAfterTypingUnlessATagIsStillOpen()
    {
        var client = new FakePreview();
        await using var model = new DesignerViewModel(client, new InlineDispatcher());
        var document = Document("view.xaml");
        client.Render = request => Task.FromResult(Scaled(request));
        await model.OpenAsync(document);
        // The clock may be late on a busy machine but never early, so only the pause itself is measured.
        var sooner = await Pause("<Grid />");
        Assert.True(sooner >= TimeSpan.FromMilliseconds(180), sooner.ToString());
        var open = await Pause("<Grid><");
        Assert.True(open >= TimeSpan.FromMilliseconds(380), open.ToString());
        var shortest = sooner;
        for (int attempt = 0; attempt < 10 && shortest >= TimeSpan.FromMilliseconds(380); attempt++) shortest = await Pause($"<Grid Width=\"{attempt}\" />");
        Assert.True(shortest < TimeSpan.FromMilliseconds(380), shortest.ToString());

        // An answer with the elements it had was not rendered, so it says nothing about how long a render takes.
        client.Render = async request =>
        {
            await Task.Delay(300);
            return Scaled(request, () => "slow");
        };
        await Pause("<Grid Height=\"1\" />");
        client.Render = request => Task.FromResult(Scaled(request, () => "slow"));
        Assert.True(await Pause("<Grid  Height=\"1\" />") >= TimeSpan.FromMilliseconds(380));
        Assert.True(await Pause("<Grid   Height=\"1\" />") >= TimeSpan.FromMilliseconds(380));

        async Task<TimeSpan> Pause(string text)
        {
            int before = client.Requests.Count;
            var watch = Stopwatch.StartNew();
            document.Content = text;
            await Until(() => client.Requests.Count > before, "a live render");
            var elapsed = watch.Elapsed;
            await Until(() => model.IsCurrent && !model.IsBusy, "its answer");
            return elapsed;
        }
    }

    [Fact]
    public async Task TheDiagnosticsOfARenderAreCountedOnce()
    {
        var client = new FakePreview
        {
            Render = request => Task.FromResult(Snapshot(request.Version) with
            {
                Diagnostics = [.. Enumerable.Range(0, 500).Select(index => new PreviewDiagnostic("Binding " + index, index < 3 ? "Error" : "Warning"))]
            })
        };
        await using var model = new DesignerViewModel(client, new InlineDispatcher()) { AutoRefresh = false };
        int counted = 0;
        model.PropertyChanged += (_, args) => counted += args.PropertyName == nameof(DesignerViewModel.ErrorCount) ? 1 : 0;
        await model.OpenAsync(Document("view.xaml"));
        Assert.Equal((3, 497), (model.ErrorCount, model.WarningCount));
        Assert.InRange(counted, 1, 3);
    }
}
