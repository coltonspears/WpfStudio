using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.BraceCompletion.Implementation;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Braces;

/// <summary>
/// A line under the closing brace that can be typed over.
/// </summary>
internal sealed class ClosingBraceMark : IBraceCompletionAdornmentService
{
    private const double Thickness = 2;

    private readonly EditorView _view;
    private readonly IEditorFormatMap _formats;

    /// <summary>
    /// Begins to follow an editor.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="formats">Its colors.</param>
    public ClosingBraceMark(EditorView view, IEditorFormatMap formats)
    {
        _view = view;
        _formats = formats;
        view.LayoutChanged += (_, _) => DrawWhereMissing();
    }

    /// <inheritdoc/>
    public ITrackingPoint? Point
    {
        get;
        set
        {
            if (ReferenceEquals(field, value))
            {
                return;
            }

            field = value;
            Marks.RemoveAllAdornments();
            DrawWhereMissing();
        }
    }

    private IAdornmentLayer Marks => _view.GetAdornmentLayer(PredefinedAdornmentLayers.BraceCompletion);

    private void DrawWhereMissing()
    {
        if (Point?.GetPoint(_view.TextSnapshot) is not { Position: > 0 } end
            || !Marks.IsEmpty
            || _view.TextViewLines.GetTextViewLineContainingBufferPosition(end - 1) is not { } line)
        {
            return;
        }

        var brace = line.GetCharacterBounds(end - 1);
        var mark = new Rectangle
        {
            Width = brace.Width,
            Height = Thickness,
            Fill = _formats.GetProperties(BraceCompletionFormat.FormatName)[EditorFormatDefinition.BackgroundBrushId] as Brush
        };
        Canvas.SetLeft(mark, brace.Left);
        Canvas.SetTop(mark, brace.TextBottom - Thickness);
        Marks.AddAdornment(AdornmentPositioningBehavior.TextRelative, new SnapshotSpan(end - 1, 1), null, mark, null);
    }
}
