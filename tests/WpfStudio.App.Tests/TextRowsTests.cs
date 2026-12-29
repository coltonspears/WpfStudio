using System.Windows;
using System.Windows.Controls;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Controls.Editor;

namespace WpfStudio.App.Tests;

/// <summary>On a line with a row above its text, marks and controls in the text stay with the text.</summary>
public sealed class TextRowsTests
{
    private const double RowHeight = 14;

    /// <summary>Puts a control before the second line, as the row of references is.</summary>
    private sealed class RowAbove(FrameworkElement chip) : VisualLineElementGenerator
    {
        public override int GetFirstInterestedOffset(int startOffset)
        {
            int second = CurrentContext.Document.GetLineByNumber(2).Offset;
            return CurrentContext.VisualLine.FirstDocumentLine.LineNumber != 2 ? -1 : startOffset <= second ? second : startOffset <= second + 1 ? second + 1 : -1;
        }

        public override VisualLineElement ConstructElement(int offset)
        {
            if (offset > CurrentContext.Document.GetLineByNumber(2).Offset) return new BaselineNote(chip);
            var row = new Canvas
            {
                Height = RowHeight + CurrentContext.TextView.DefaultBaseline
            };
            TextBlock.SetBaselineOffset(row, row.Height);
            return new BaselineNote(row);
        }
    }

    [Fact]
    public Task MarksAndControlsStayWithTheText() => WpfTest.RunAsync(() => EditorTest.InEditorAsync("rows.txt", "first\nsecond\nthird", editor =>
    {
        var view = editor.TextArea.TextView;
        var chip = new Border
        {
            Width = 20,
            Height = 10
        };
        TextBlock.SetBaselineOffset(chip, 8);
        view.ElementGenerators.Add(new RowAbove(chip));
        view.Redraw();
        WpfTest.Settle();
        var line = view.GetVisualLine(2);
        Assert.InRange(line.Height, view.DefaultLineHeight + RowHeight - 1, view.DefaultLineHeight + RowHeight + 1);

        // A name on it is marked as high as any other, and at the bottom of the line.
        var place = Assert.Single(TextRows.Of(view, new TextSegment
        {
            StartOffset = editor.Document.GetLineByNumber(2).Offset,
            Length = 6
        }));
        Assert.Equal(view.DefaultLineHeight, place.Height, 1);
        Assert.Equal(line.VisualTop + line.Height - view.VerticalOffset, place.Bottom, 1);

        // So is the whole line, which is what the caret's line is highlighted by. A line without such a row is taken whole.
        var row = TextRows.OfLine(view, line);
        Assert.Equal(place.Top, row.Top, 1);
        Assert.Equal(place.Bottom, row.Bottom, 1);
        Assert.Equal(view.ActualWidth, row.Width);
        Assert.Equal(view.GetVisualLine(1).Height, TextRows.OfLine(view, view.GetVisualLine(1)).Height);

        // The control stands on the line's baseline, not at its top.
        double top = chip.TranslatePoint(default, view).Y;
        Assert.Equal(line.VisualTop - view.VerticalOffset + line.TextLines[0].Baseline, top + 8, 1);

        // A selection of several lines leaves no gap between them.
        editor.Select(0, editor.Document.TextLength);
        WpfTest.Settle();
        line = view.GetVisualLine(2);
        var shape = new BackgroundGeometryBuilder();
        TextRows.AddSelected(shape, view, new TextSegment
        {
            StartOffset = 0,
            Length = editor.Document.TextLength
        });
        Assert.InRange(shape.CreateGeometry().Bounds.Height, line.Height + 2 * view.DefaultLineHeight - 2, line.Height + 2 * view.DefaultLineHeight + 2);
        return Task.CompletedTask;
    }));
}
