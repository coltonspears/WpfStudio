using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Host.Editing.Views;
using WpfStudio.Extensions.Tests.Editing.Samples;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// When an extension hears that the lines of an editor have changed.
/// </summary>
/// <param name="ui">The UI thread.</param>
[Collection(HostCollection.Name)]
public sealed class ViewLayoutTests(UiThread ui)
{
    private const double RoomForTwoLines = 40;

    [Fact]
    public Task EditorWithoutHeightStillHasALine() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();

        var view = MakeNew(host, "one\r\ntwo", height: 0);

        var line = Assert.Single(view.TextViewLines);
        Assert.Equal("one", line.Extent.GetText());
        Assert.True(line.Height > 0);
    });

    [Fact]
    public Task TwoEditorsThatFollowEachOtherLeaveRoomForTheUser() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var text = string.Join("\r\n", Enumerable.Range(0, 50));
        var left = MakeNew(host, text, RoomForTwoLines);
        var right = MakeNew(host, text, RoomForTwoLines);
        var first = new LineAsker(left, right);
        var second = new LineAsker(right, left);

        left.TextBuffer.Insert(0, "x");

        // The stack would have run out if they called each other, and this would never come back if they didn't wait.
        await Dispatcher.Yield(DispatcherPriority.Input);
        await Dispatcher.Yield(DispatcherPriority.Input);
        left.Close();
        right.Close();

        Assert.True(first.Times > 0 && second.Times > 0);
        Assert.Empty(host.Troubles);
    });

    [Fact]
    public Task AskingForTheLinesTellsNobodyBeforeTheAnswer() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var view = MakeNew(host, "one\r\ntwo", height: 200);
        var seen = new List<TextViewLayoutChangedEventArgs>();
        view.LayoutChanged += (_, e) => seen.Add(e);

        view.Area.TextView.Redraw();
        Assert.Equal(2, view.TextViewLines.Count);
        Assert.Empty(seen);

        await Dispatcher.Yield(DispatcherPriority.Background);
        Assert.Equal(2, Assert.Single(seen).NewOrReformattedLines.Count);
    });

    [Fact]
    public Task LayoutsThatNobodyHasHeardOfAreToldAsOne() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var view = MakeNew(host, "one\r\ntwo\r\nthree", height: 200);
        var seen = new List<TextViewLayoutChangedEventArgs>();
        view.LayoutChanged += (_, e) => seen.Add(e);

        // Each answer needs the lines laid out again, and the first layout's own lines are gone with the second.
        view.Area.TextView.Redraw();
        _ = view.TextViewLines.Count;
        view.Area.TextView.Redraw();
        _ = view.TextViewLines.Count;
        await Dispatcher.Yield(DispatcherPriority.Background);

        Assert.All(Assert.Single(seen).NewOrReformattedLines, line => Assert.True(line.IsValid));
        Assert.Equal(3, seen.Single().NewOrReformattedLines.Count);
    });

    private static EditorView MakeNew(RunningHost host, string text, double height)
    {
        var parts = host.Get<ExtensionComposition>();
        var buffers = parts.GetService<ITextBufferFactoryService>();
        var view = Assert.IsType<EditorView>(parts.GetService<ITextEditorFactoryService>().CreateTextView(buffers.CreateTextBuffer(text, buffers.TextContentType)));
        var window = new Border
        {
            Child = view.VisualElement
        };
        window.Measure(new Size(400, height));
        window.Arrange(new Rect(0, 0, 400, height));
        window.UpdateLayout();

        return view;
    }
}
