using System.Windows;
using Microsoft.VisualStudio.Text.Editor;

namespace Microsoft.VisualStudio.Text.Differencing;

/// <summary>
/// Shows two texts and where they differ.
/// </summary>
public interface IWpfDifferenceViewer : IDifferenceViewer
{
    /// <summary>
    /// The viewer is ready.
    /// </summary>
    bool IsInitialized { get; }

    /// <summary>
    /// The editor that shows both texts in one.
    /// </summary>
    new IWpfTextView InlineView { get; }

    /// <summary>
    /// The editor on the left.
    /// </summary>
    new IWpfTextView LeftView { get; }

    /// <summary>
    /// The editor on the right.
    /// </summary>
    new IWpfTextView RightView { get; }

    /// <summary>
    /// The host of the editor that shows both texts.
    /// </summary>
    IWpfTextViewHost InlineHost { get; }

    /// <summary>
    /// The host of the editor on the left.
    /// </summary>
    IWpfTextViewHost LeftHost { get; }

    /// <summary>
    /// The host of the editor on the right.
    /// </summary>
    IWpfTextViewHost RightHost { get; }

    /// <summary>
    /// The element that shows everything.
    /// </summary>
    FrameworkElement VisualElement { get; }

    /// <summary>
    /// Gets the viewer ready.
    /// </summary>
    void Initialize(IDifferenceBuffer differenceBuffer, CreateTextViewHostCallback createTextViewHost, IEditorOptions parentOptions = null);
}
