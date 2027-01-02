using System.ComponentModel.Composition;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Draws a box behind each TODO, in the way of Microsoft's own example.
/// </summary>
[Export(typeof(IWpfTextViewCreationListener))]
[ContentType("text")]
[TextViewRole(PredefinedTextViewRoles.Document)]
internal sealed class TodoBoxes : IWpfTextViewCreationListener
{
    private const string LayerName = "Todo boxes";

    /// <summary>
    /// The layer, which goes below the text.
    /// </summary>
    [Export(typeof(AdornmentLayerDefinition))]
    [Name(LayerName)]
    [Order(After = PredefinedAdornmentLayers.Selection, Before = PredefinedAdornmentLayers.Text)]
    public AdornmentLayerDefinition? Layer { get; }

    /// <summary>
    /// The layer of an editor.
    /// </summary>
    /// <param name="view">The editor.</param>
    public static IAdornmentLayer LayerOf(IWpfTextView view) => view.GetAdornmentLayer(LayerName);

    /// <inheritdoc/>
    public void TextViewCreated(IWpfTextView textView) => textView.LayoutChanged += (_, e) =>
    {
        foreach (var line in e.NewOrReformattedLines)
        {
            Draw(textView, line.Extent);
        }
    };

    private static void Draw(IWpfTextView view, SnapshotSpan line)
    {
        var index = line.GetText().IndexOf("TODO", StringComparison.Ordinal);
        if (index < 0)
        {
            return;
        }

        var span = new SnapshotSpan(line.Start + index, 4);
        if (view.TextViewLines.GetMarkerGeometry(span) is not { } shape)
        {
            // It is beyond the edge of the editor.
            return;
        }

        var box = new Rectangle { Width = shape.Bounds.Width, Height = shape.Bounds.Height, Fill = Brushes.Yellow };
        Canvas.SetLeft(box, shape.Bounds.Left);
        Canvas.SetTop(box, shape.Bounds.Top);
        LayerOf(view).AddAdornment(AdornmentPositioningBehavior.TextRelative, span, null, box, null);
    }
}
