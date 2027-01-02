using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Host.Editing.Commands;
using WpfStudio.Extensions.Host.Editing.Views;
using WpfStudio.Extensions.Tests.Editing.Samples;
using WpfStudio.Extensions.Tests.Host;
using DrawnText = ICSharpCode.AvalonEdit.Rendering.TextView;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// Editors that extensions make for texts of their own.
/// </summary>
/// <param name="ui">The UI thread.</param>
[Collection(HostCollection.Name)]
public sealed class GuestEditorTests(UiThread ui)
{
    [Fact]
    public Task OlderEditorShowsTheTextOfItsBuffer() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync(typeof(PairFilter), typeof(CountMarginProvider));
        var adapters = Service<IVsEditorAdaptersFactoryService>(host);
        var (lines, older) = Make(adapters, "one two");

        Assert.Null(adapters.GetWpfTextView(older));
        Assert.Equal(VSConstants.S_OK, older.Initialize(lines, 0, (uint)TextViewInitFlags.VIF_VSCROLL, null));

        var view = Show(adapters.GetWpfTextView(older));
        Assert.Equal("one two", view.Editor.Text);
        Assert.Same(adapters.GetDocumentBuffer(lines), view.TextBuffer);
        Assert.Same(lines, adapters.GetBufferAdapter(view.TextBuffer));
        Assert.Same(older, adapters.GetViewAdapter(view));
        Assert.NotNull(adapters.GetWpfTextViewHost(older).GetTextViewMargin(CountMargin.MarginName));

        // The filter of an extension answers the first asterisk with a second one.
        view.Editor.CaretOffset = 7;
        view.Area.Type("*");
        Assert.Equal("one two**", view.TextBuffer.CurrentSnapshot.GetText());
        view.Editor.Undo();
        view.Editor.Undo();
        Assert.Equal("one two", view.TextBuffer.CurrentSnapshot.GetText());
        Assert.Empty(host.Troubles);
    });

    [Fact]
    public Task InitializeRefusesWhatItCantShow() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var (lines, older) = Make(Service<IVsEditorAdaptersFactoryService>(host), "");

        Assert.Equal(VSConstants.E_INVALIDARG, older.Initialize(null, 0, 0, null));
        Assert.Throws<InvalidOperationException>(() => older.GetCaretPos(out _, out _));
        Assert.Equal(VSConstants.S_OK, older.Initialize(lines, 0, 0, null));
        Assert.Equal(VSConstants.E_UNEXPECTED, older.Initialize(lines, 0, 0, null));
    });

    [Fact]
    public Task InitializeSetsTheEditorUp() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var adapters = Service<IVsEditorAdaptersFactoryService>(host);
        var (lines, older) = Make(adapters, "");
        var look = new INITVIEW
        {
            fVisibleWhitespace = 1,
            fVirtualSpace = 1,
            fWidgetMargin = 1
        };

        older.Initialize(lines, 0, (uint)(TextViewInitFlags.VIF_HSCROLL | TextViewInitFlags.VIF_SET_VISIBLE_WHITESPACE | TextViewInitFlags.VIF_SET_WIDGET_MARGIN), [look]);

        var view = Show(adapters.GetWpfTextView(older));
        Assert.True(view.Editor.Options.ShowSpaces);
        Assert.False(view.Editor.Options.EnableVirtualSpace);
        Assert.Equal((ScrollBarVisibility.Auto, ScrollBarVisibility.Hidden), (view.Editor.HorizontalScrollBarVisibility, view.Editor.VerticalScrollBarVisibility));
    });

    [Fact]
    public Task OptionsChangeTheEditor() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var view = MakeNew(host, "one");
        Assert.False(view.Editor.ShowLineNumbers);

        view.Options.SetOptionValue(DefaultTextViewHostOptions.LineNumberMarginId, true);
        view.Options.SetOptionValue(DefaultTextViewOptions.WordWrapStyleId, WordWrapStyles.WordWrap);
        view.Options.SetOptionValue(DefaultTextViewOptions.ViewProhibitUserInputId, true);
        view.Area.Type("x");

        Assert.True(view.Editor.ShowLineNumbers);
        Assert.True(view.Editor.WordWrap);
        Assert.Equal("one", view.Editor.Text);
    });

    [Fact]
    public Task SetStateFlagsLocksTheText() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var adapters = Service<IVsEditorAdaptersFactoryService>(host);
        var (lines, older) = Make(adapters, "one");
        lines.SetStateFlags((uint)BUFFERSTATEFLAGS.BSF_USER_READONLY);
        older.Initialize(lines, 0, 0, null);
        var view = Show(adapters.GetWpfTextView(older));

        view.Area.Type("x");
        Assert.Equal("one", view.Editor.Text);

        lines.SetStateFlags(0);
        view.Area.Type("x");
        Assert.Equal("xone", view.Editor.Text);
    });

    [Fact]
    public Task NewerEditorIsToldOfAndHasNoOlderForm() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync(typeof(PairFilter), typeof(CountMarginProvider));
        var factory = Service<ITextEditorFactoryService>(host);
        List<ITextView> created = [];
        factory.TextViewCreated += (_, e) => created.Add(e.TextView);

        var view = Show(factory.CreateTextView(BufferOf(host, "one"), factory.CreateTextViewRoleSet(PredefinedTextViewRoles.Interactive)));

        Assert.Equal([view], created);
        Assert.True(view.Roles.Contains(PredefinedTextViewRoles.Interactive));
        Assert.False(view.Roles.Contains(PredefinedTextViewRoles.Document));
        Assert.Null(Service<IVsEditorAdaptersFactoryService>(host).GetViewAdapter(view));
        Assert.NotNull(factory.CreateTextViewHost(view, setFocus: false).GetTextViewMargin(CountMargin.MarginName));
        view.Area.Type("*");
        Assert.Equal("*one", view.Editor.Text);
        Assert.Empty(host.Troubles);
    });

    [Fact]
    public Task TypingOpensTheListOfExtensions() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync(typeof(FruitSource), typeof(FruitCommit));
        var view = MakeNew(host, "eat ");
        view.Editor.CaretOffset = 4;

        view.Area.Type("a");
        await WaitAsync(() => host.Maker.Offers.Count > 0);

        var offer = Assert.Single(host.Maker.Offers);
        Assert.Equal(["apple", "apricot"], offer.Items.Select(item => item.Text));
        host.Maker.Accept(offer.Items[0], ".");
        await WaitAsync(() => view.Editor.Text.EndsWith('.'));
        Assert.Equal("eat apple.", view.TextBuffer.CurrentSnapshot.GetText());
        Assert.Empty(host.Troubles);
    });

    [Fact]
    public Task CharacterThatTakesAnEntryLeavesRoomForTheNextList() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync(typeof(FruitSource), typeof(FruitCommit));
        var view = MakeNew(host, "");
        view.Area.Type("a");
        await WaitAsync(() => host.Maker.Offers.Count > 0);
        var first = host.Maker.Offers.Single();
        first.Listener?.OnShown(new RecordedList(first.Items[0]));

        host.Maker.Accept(first.Items[0], ".");
        await WaitAsync(() => view.Editor.Text.EndsWith('.'));
        view.Area.Type("a");
        await WaitAsync(() => host.Maker.Offers.Count > 1);

        Assert.Equal("apple.a", view.Editor.Text);
        Assert.Equal(6, host.Maker.Offers.Last().Start);
        Assert.Empty(host.Troubles);
    });

    [Fact]
    public Task CommandOpensTheListOfExtensions() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync(typeof(FruitSource));
        var adapters = Service<IVsEditorAdaptersFactoryService>(host);
        var (lines, older) = Make(adapters, "ap");
        older.Initialize(lines, 0, 0, null);
        var view = Show(adapters.GetWpfTextView(older));
        view.Editor.CaretOffset = 2;
        var command = EditorCommands.Complete;
        var group = command.Guid;

        ((IOleCommandTarget)older).Exec(ref group, (uint)command.ID, 0, 0, 0);
        await WaitAsync(() => host.Maker.Offers.Count > 0);

        Assert.Equal(2, Assert.Single(host.Maker.Offers).Length);
    });

    [Fact]
    public Task HoverShowsWhatExtensionsSay() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync(typeof(WordHover));
        var view = MakeNew(host, "one two");

        Hover(view);

        await WaitAsync(() => TipsOf(view).Agents.Count > 0);
        Assert.Single(TipsOf(view).Agents);
        Assert.Empty(host.Troubles);
    });

    [Fact]
    public Task HoverOverAFileIsLeftToTheWindow() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("one two", typeof(WordHover));

        Hover(shown.View);
        await Task.Delay(200);

        Assert.Empty(TipsOf(shown.View).Agents);
    });

    [Fact]
    public Task TwoEditorsShareOneText() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var buffer = BufferOf(host, "one");
        var factory = Service<ITextEditorFactoryService>(host);
        var first = Show(factory.CreateTextView(buffer));
        var second = Show(factory.CreateTextView(buffer));

        first.Area.Type("x");
        Assert.Equal("xone", second.Editor.Text);

        first.Close();
        second.Area.Type("y");
        Assert.True(first.IsClosed);
        Assert.Equal("xyone", buffer.CurrentSnapshot.GetText());
        Assert.Empty(host.Troubles);
    });

    [Fact]
    public Task EditorForAnOpenFileShowsTheSameText() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("one");
        var view = Show(Service<ITextEditorFactoryService>(shown.Host).CreateTextView(shown.View.TextBuffer));

        view.Area.Type("x");
        Assert.Equal("xone", shown.Editor.Text);

        view.Close();
        shown.Type("y");
        Assert.Equal(5, shown.Editor.Text.Length);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task WordsAreColoredAsInFiles() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync(typeof(BlueWords), typeof(BlueFormat));
        var kinds = Service<IContentTypeRegistryService>(host);
        var buffer = Service<ITextBufferFactoryService>(host).CreateTextBuffer("the sky", kinds.GetContentType("CSharp"));
        var view = Show(Service<ITextEditorFactoryService>(host).CreateTextView(buffer));

        var brushes = view.Area.TextView.VisualLines
            .Single()
            .Elements
            .Select(element => element.TextRunProperties.ForegroundBrush)
            .OfType<SolidColorBrush>()
            .Select(brush => brush.Color);

        Assert.Contains(Colors.DodgerBlue, brushes);
    });

    private static ISpaceReservationManager TipsOf(EditorView view) =>
        ((IWpfTextView)view).GetSpaceReservationManager(IntellisenseSpaceReservationManagerNames.QuickInfoSpaceReservationManagerName);

    // Without a window the mouse is always at the upper left.
    private static void Hover(EditorView view) => view.Area.TextView.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0)
    {
        RoutedEvent = DrawnText.MouseHoverEvent
    });

    private static T Service<T>(RunningHost host)
        where T : class => host.Get<ExtensionComposition>().GetService<T>();

    private static ITextBuffer BufferOf(RunningHost host, string text)
    {
        var buffers = Service<ITextBufferFactoryService>(host);

        return buffers.CreateTextBuffer(text, buffers.TextContentType);
    }

    private static EditorView MakeNew(RunningHost host, string text) => Show(Service<ITextEditorFactoryService>(host).CreateTextView(BufferOf(host, text)));

    private static OlderParts Make(IVsEditorAdaptersFactoryService adapters, string text)
    {
        var lines = Assert.IsAssignableFrom<IVsTextLines>(adapters.CreateVsTextBufferAdapter(null));
        lines.InitializeContent(text, text.Length);

        return new OlderParts(lines, adapters.CreateVsTextViewAdapter(null));
    }

    // As an extension would: what goes into its window is what the host of the editor names.
    private static EditorView Show(IWpfTextView? made)
    {
        var view = Assert.IsType<EditorView>(made);
        var host = view.Properties.GetProperty<IWpfTextViewHost>(typeof(IWpfTextViewHost)).HostControl;
        var window = new Border
        {
            Child = host
        };
        window.Measure(new Size(400, 200));
        window.Arrange(new Rect(0, 0, 400, 200));
        window.UpdateLayout();

        return view;
    }

    private static async Task WaitAsync(Func<bool> isDone)
    {
        for (var turn = 0; turn < 250 && !isDone(); turn++)
        {
            await Task.Delay(20);
        }
    }

    private sealed record OlderParts(IVsTextLines Lines, IVsTextView View);
}
