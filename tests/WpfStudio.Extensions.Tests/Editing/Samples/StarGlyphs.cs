using System.ComponentModel.Composition;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Formatting;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Draws the stars.
/// </summary>
[Export(typeof(IGlyphFactoryProvider))]
[Name("Stars")]
[Order(After = "VsTextMarker")]
[ContentType("code")]
[TagType(typeof(StarTag))]
internal sealed class StarGlyphs : IGlyphFactoryProvider, IGlyphFactory
{
    /// <inheritdoc/>
    public IGlyphFactory GetGlyphFactory(IWpfTextView view, IWpfTextViewMargin margin) => this;

    /// <inheritdoc/>
    public UIElement? GenerateGlyph(IWpfTextViewLine line, IGlyphTag tag) => tag is StarTag ? new Ellipse { Width = 9, Height = 9, Fill = Brushes.Gold } : null;
}
