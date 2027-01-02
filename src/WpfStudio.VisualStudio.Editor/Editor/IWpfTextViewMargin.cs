using System.Windows;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// A strip beside an editor.
/// </summary>
public interface IWpfTextViewMargin : ITextViewMargin
{
    /// <summary>
    /// What it shows.
    /// </summary>
    FrameworkElement VisualElement { get; }
}
