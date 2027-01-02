using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using Microsoft.VisualStudio.Text.Formatting;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// The lines that an editor has laid out.
/// </summary>
public interface IWpfTextViewLineCollection : ITextViewLineCollection
{
    /// <summary>
    /// The lines.
    /// </summary>
    ReadOnlyCollection<IWpfTextViewLine> WpfTextViewLines { get; }

    /// <summary>
    /// The first line that can be seen.
    /// </summary>
    new IWpfTextViewLine FirstVisibleLine { get; }

    /// <summary>
    /// The last line that can be seen.
    /// </summary>
    new IWpfTextViewLine LastVisibleLine { get; }

    /// <summary>
    /// A line by its number in this list.
    /// </summary>
    new IWpfTextViewLine this[int index] { get; }

    /// <summary>
    /// The outline of text, or nothing where it is not laid out.
    /// </summary>
    Geometry GetMarkerGeometry(SnapshotSpan bufferSpan);

    /// <summary>
    /// The outline of text.
    /// </summary>
    Geometry GetMarkerGeometry(SnapshotSpan bufferSpan, bool clipToViewport, Thickness padding);

    /// <summary>
    /// The outline of text, as high as the text.
    /// </summary>
    Geometry GetTextMarkerGeometry(SnapshotSpan bufferSpan);

    /// <summary>
    /// The outline of text, as high as the text.
    /// </summary>
    Geometry GetTextMarkerGeometry(SnapshotSpan bufferSpan, bool clipToViewport, Thickness padding);

    /// <summary>
    /// The outline of text, as high as the lines.
    /// </summary>
    Geometry GetLineMarkerGeometry(SnapshotSpan bufferSpan);

    /// <summary>
    /// The outline of text, as high as the lines.
    /// </summary>
    Geometry GetLineMarkerGeometry(SnapshotSpan bufferSpan, bool clipToViewport, Thickness padding);

    /// <summary>
    /// The line with a position, or null.
    /// </summary>
    new IWpfTextViewLine GetTextViewLineContainingBufferPosition(SnapshotPoint bufferPosition);
}
