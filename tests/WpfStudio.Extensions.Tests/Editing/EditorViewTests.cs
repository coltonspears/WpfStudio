using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Operations;
using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Tests.Editing.Samples;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// Extensions in an editor of WpfStudio.
/// </summary>
/// <param name="ui">The UI thread.</param>
[Collection(HostCollection.Name)]
public sealed class EditorViewTests(UiThread ui)
{
    [Fact]
    public Task EveryPartOfTheEditorIsComplete() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();

        // The sample has one of its own, which shows that a part without its imports doesn't harm the others.
        Assert.DoesNotContain(host.Get<ExtensionComposition>().FindFaults(), fault => !fault.Part.StartsWith("Sample.", StringComparison.Ordinal));
    });

    [Fact]
    public Task LinesCaretAndSelection() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("first\r\nsecond line\r\nthird");
        var view = shown.View;

        Assert.Equal(3, view.TextViewLines.Count);
        Assert.Equal("second line", view.TextViewLines[1].Extent.GetText());
        Assert.Equal(2, view.TextViewLines[0].LineBreakLength);
        Assert.Equal(view.TextViewLines[0].Bottom, view.TextViewLines[1].Top);

        var second = view.TextSnapshot.GetLineFromLineNumber(1);
        view.Caret.MoveTo(second.Start + 3);
        Assert.Equal(10, shown.Editor.CaretOffset);
        view.Selection.Select(new SnapshotSpan(second.Start, 6), isReversed: true);
        Assert.Equal("second", shown.Editor.SelectedText);
        Assert.True(view.Selection.IsReversed);
        var bounds = view.TextViewLines[1].GetCharacterBounds(second.Start + 1);
        Assert.True(bounds.Left > 0 && bounds.Width > 0);
        Assert.Equal(second.Start + 1, view.TextViewLines[1].GetBufferPositionFromXCoordinate(bounds.Left + 1));
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task ConventionsAreAnOptionOfTheEditor() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("text");
        var before = ConventionsOf(shown.View);
        var changes = new List<string>();
        shown.View.Options.OptionChanged += (_, change) => changes.Add(change.OptionId);

        shown.Document.Conventions = new Dictionary<string, string> { ["max_line_length"] = "100" };
        shown.Host.Messenger.Send(new DocumentChangedMessage(shown.Document, DocumentChange.Configured));

        Assert.Empty(before);
        Assert.Equal("100", ConventionsOf(shown.View)["MAX_LINE_LENGTH"]);
        Assert.Equal(["CodingConventionsSnapshot"], changes);
    });

    [Fact]
    public Task AdornmentsFollowTheText() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("one\r\n// TODO two\r\nthree", typeof(TodoBoxes));
        var layer = TodoBoxes.LayerOf(shown.View);

        var box = Assert.IsType<Rectangle>(Assert.Single(layer.Elements).Adornment);
        var line = shown.View.TextViewLines[1];
        Assert.Equal(line.TextTop, System.Windows.Controls.Canvas.GetTop(box), tolerance: 2.0);

        shown.Editor.Document.Insert(0, "zero\r\n");
        shown.Arrange();
        Assert.Equal(shown.View.TextViewLines[2].TextTop, System.Windows.Controls.Canvas.GetTop(Assert.Single(layer.Elements).Adornment), tolerance: 2.0);

        shown.Editor.Document.Text = "nothing";
        shown.Arrange();
        Assert.Empty(layer.Elements);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task ClassifiedTextIsColored() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("the sky above", typeof(BlueWords), typeof(BlueFormat));

        var line = shown.Editor.TextArea.TextView.GetOrConstructVisualLine(shown.Editor.Document.Lines[0]);
        var sky = line.Elements.Single(element => element.RelativeTextOffset == 4);
        Assert.Equal(3, sky.DocumentLength);
        Assert.Equal(Colors.DodgerBlue, Assert.IsType<SolidColorBrush>(sky.TextRunProperties.ForegroundBrush).Color);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task FaultsAreUnderlined() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("a bad word", typeof(BadWords));
        var brush = Assert.IsType<SolidColorBrush>(shown.Host.Get<ExtensionComposition>().GetService<IEditorFormatMapService>().GetEditorFormatMap(shown.View).GetProperties(PredefinedErrorTypeNames.Warning)[EditorFormatDefinition.ForegroundBrushId]);
        var bad = shown.View.TextViewLines.GetTextMarkerGeometry(new SnapshotSpan(shown.View.TextSnapshot, 2, 3)).Bounds;

        var (marked, clean) = (shown.ColorsIn(bad), shown.ColorsIn(new Rect(bad.Right + 10, bad.Top, 20, bad.Height)));

        // The thin line is blended with what is behind it, which is black here, as the text is.
        Assert.Equal([Colors.Black], clean);
        Assert.Contains(marked, color => color.R > 0 && Math.Abs((color.B / (double)color.R) - (brush.Color.B / (double)brush.Color.R)) < 0.2);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task ElementsStandInTheText() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("a red car", typeof(Swatches));
        var line = shown.View.TextViewLines[0];
        var letter = new SnapshotPoint(shown.View.TextSnapshot, 2);

        Assert.Equal(line.GetCharacterBounds(letter - 1).Right + Swatches.Side, line.GetCharacterBounds(letter).Left, tolerance: 0.5);
        Assert.Equal(Swatches.Side, line.GetExtendedCharacterBounds(letter).Width - line.GetCharacterBounds(letter).Width, tolerance: 0.5);

        // The same element comes again with the line.
        shown.Editor.CaretOffset = 9;
        shown.Type("s");
        Assert.Equal("a red cars", shown.Editor.Text);
        Assert.Contains(Colors.Red, shown.ColorsIn(new Rect(line.GetExtendedCharacterBounds(letter).Left, line.Top, Swatches.Side, line.Height)));
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task FailureIsToldOnce() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("", typeof(FailingListener));

        shown.Type("abc");

        Assert.Equal("abc", shown.Editor.Text);
        Assert.Equal("Not today", Assert.Single(shown.Troubles).Error.Message);
    });

    [Fact]
    public Task ExtensionIndentsNewLines() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("one", typeof(DeepIndent));

        shown.Editor.CaretOffset = 3;
        shown.Type("\n");
        shown.Type("two");

        Assert.Equal($"one{Environment.NewLine}\t  two", shown.Editor.Text);


        // The three letters, and then the new line with its indentation as one.
        for (var step = 0; step < 4; step++)
        {
            shown.Editor.Undo();
        }

        Assert.Equal("one", shown.Editor.Text);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task MarginsAndGlyphs() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("one\r\nstar\r\nthree", typeof(CountMarginProvider), typeof(StarTagger), typeof(StarGlyphs));

        var count = Assert.IsType<CountMargin>(shown.Edges.GetTextViewMargin(CountMargin.MarginName));
        Assert.Equal("16", count.Text);
        Assert.Equal(20, count.ActualHeight);
        shown.Type("x");
        Assert.Equal("17", count.Text);

        var glyphs = Assert.IsType<System.Windows.Controls.Canvas>(shown.Edges.GetTextViewMargin(PredefinedMarginNames.Glyph), exactMatch: false);
        var star = Assert.Single(glyphs.Children.OfType<Ellipse>());
        Assert.Equal(shown.View.TextViewLines[1].TextTop, System.Windows.Controls.Canvas.GetTop(star));
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task FiltersSeeTyping() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("", typeof(PairFilter));

        shown.Type("a*b");
        Assert.Equal("a*b*", shown.Editor.Text);

        shown.Editor.Text = "";
        shown.Type("cw");
        shown.Run(EditingCommands.TabForward);
        Assert.Equal("Console.WriteLine();", shown.Editor.Text);
        shown.Run(EditingCommands.EnterParagraphBreak);
        Assert.Equal($"Console.WriteLine();{Environment.NewLine}", shown.Editor.Text);
        shown.Run(ApplicationCommands.Undo);
        Assert.Equal("Console.WriteLine();", shown.Editor.Text);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task HandlersSeeCommands() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("// one", typeof(CommentHandler));

        shown.Editor.CaretOffset = 6;
        shown.Run(EditingCommands.EnterParagraphBreak);
        shown.Type("two");
        Assert.Equal($"// one{Environment.NewLine}// two", shown.Editor.Text);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task OlderInterfaces() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("first\r\nsecond line\r\nthird");
        var manager = shown.Host.Service<SVsTextManager, IVsTextManager>();

        Assert.Equal(VSConstants.S_OK, manager.GetActiveView(1, null, out var older));
        older.SetSelection(1, 0, 1, 6);
        older.GetSelectedText(out var selected);
        Assert.Equal("second", selected);
        older.GetCaretPos(out var line, out var column);
        Assert.Equal((1, 6), (line, column));
        older.ReplaceTextOnLine(1, 0, 6, "2nd", 3);
        Assert.Equal("first\r\n2nd line\r\nthird", shown.Editor.Text);

        older.GetBuffer(out var lines);
        lines.GetLineText(1, 0, 2, 2, out var text);
        Assert.Equal("2nd line\r\nth", text);
        lines.GetLastLineIndex(out var last, out var end);
        Assert.Equal((2, 5), (last, end));

        var data = (IVsUserData)older;
        var key = DefGuidList.guidIWpfTextViewHost;
        data.GetData(ref key, out var host);
        Assert.Same(shown.View, ((IWpfTextViewHost)host).TextView);

        var adapters = shown.Host.Get<ExtensionComposition>().GetService<IVsEditorAdaptersFactoryService>();
        Assert.Same(shown.View, adapters.GetWpfTextView(older));
        Assert.Same(shown.View.TextBuffer, adapters.GetDataBuffer(lines));
        Assert.Same(lines, adapters.GetBufferAdapter(shown.View.TextBuffer));
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task OperationsOfTheEditor() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("first\r\nsecond line\r\nthird");
        var operations = shown.Host.Get<ExtensionComposition>().GetService<IEditorOperationsFactoryService>().GetEditorOperations(shown.View);

        operations.MoveToEndOfDocument(extendSelection: false);
        operations.InsertText(" more");
        Assert.EndsWith("third more", shown.Editor.Text, StringComparison.Ordinal);
        operations.MoveToStartOfDocument(extendSelection: false);
        operations.SelectLine(shown.View.TextViewLines[0], extendSelection: false);
        operations.Delete();
        Assert.StartsWith("second line", shown.Editor.Text, StringComparison.Ordinal);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task ClosedEditorLeavesNothingBehind() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("star TODO bad sky", typeof(TodoBoxes), typeof(BlueWords), typeof(BadWords), typeof(StarTagger), typeof(StarGlyphs), typeof(CountMarginProvider));
        var isClosed = false;
        shown.View.Closed += (_, _) => isClosed = true;

        shown.Host.Workspace.Shut(shown.Document);

        Assert.True(isClosed);
        Assert.Single(shown.Panel.Children);
        Assert.DoesNotContain(shown.Editor.TextArea.LeftMargins, margin => margin is not (System.Windows.Shapes.Line or ICSharpCode.AvalonEdit.Editing.LineNumberMargin));
        Assert.Empty(shown.Host.Get<WpfStudio.Extensions.Host.Editing.Sessions.EditorExtensions>().Of(shown.Document.Path));
        Assert.Empty(shown.Troubles);
    });

    private static IReadOnlyDictionary<string, object> ConventionsOf(ITextView view) =>
        view.Options.GetOptionValue<IReadOnlyDictionary<string, object>>("CodingConventionsSnapshot");
}
