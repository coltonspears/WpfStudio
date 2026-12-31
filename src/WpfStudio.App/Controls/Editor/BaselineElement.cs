using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// A control in the text that stands on the line's baseline, as its <see cref="TextBlock.BaselineOffsetProperty"/> says. The editor
/// itself puts every control at the top of its line, which on a line with a row of references above it is that row.
/// </summary>
internal class BaselineElement(int documentLength, UIElement element) : InlineObjectElement(documentLength, element)
{
    public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) =>
        new Run(TextRunProperties, Element, context.VisualLine, startVisualColumn);

    private sealed class Run(TextRunProperties properties, UIElement element, VisualLine line, int column) : InlineObjectRun(1, properties, element)
    {
        /// <summary>The line is complete when its text is drawn, and only then is it known how high it stands.</summary>
        public override void Draw(DrawingContext drawingContext, Point origin, bool rightToLeft, bool sideways)
        {
            double own = TextBlock.GetBaselineOffset(Element);
            if (double.IsNaN(own)) return;
            double lower = line.GetTextLine(column).Baseline - own;
            Element.RenderTransform = Math.Abs(lower) < 0.1 ? Transform.Identity : new TranslateTransform(0, lower);
        }
    }
}

/// <summary>One that is no part of the text: the caret never stops on it.</summary>
internal sealed class BaselineNote(UIElement element) : BaselineElement(0, element)
{
    public override int GetNextCaretPosition(int visualColumn, LogicalDirection direction, CaretPositioningMode mode) => -1;
}
