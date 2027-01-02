using Microsoft.VisualStudio.Text.Editor;

namespace Microsoft.VisualStudio.Text.Differencing;

/// <summary>
/// What an editor of a difference viewer shows.
/// </summary>
public interface IDifferenceTextViewModel : ITextViewModel
{
    /// <summary>
    /// The viewer.
    /// </summary>
    IWpfDifferenceViewer Viewer { get; }

    /// <summary>
    /// Which of its editors this is.
    /// </summary>
    DifferenceViewType ViewType { get; }
}
