using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media.TextFormatting;

namespace Microsoft.VisualStudio.Text.Formatting;

/// <summary>
/// A line on the screen.
/// </summary>
public interface IWpfTextViewLine : ITextViewLine
{
    /// <summary>
    /// What can be seen of the editor.
    /// </summary>
    Rect VisibleArea { get; }

    /// <summary>
    /// The line as WPF formatted it.
    /// </summary>
    ReadOnlyCollection<TextLine> TextLines { get; }

    /// <summary>
    /// The look of the character at a position.
    /// </summary>
    TextRunProperties GetCharacterFormatting(SnapshotPoint bufferPosition);
}
