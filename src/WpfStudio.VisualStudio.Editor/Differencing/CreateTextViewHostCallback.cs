using Microsoft.VisualStudio.Text.Editor;

namespace Microsoft.VisualStudio.Text.Differencing;

/// <summary>
/// Makes an editor of a difference viewer.
/// </summary>
/// <param name="textViewModel">What the editor shows.</param>
/// <param name="roles">The roles it must have.</param>
/// <param name="options">Its options.</param>
/// <param name="visualElement">The element that shows it.</param>
/// <param name="textViewHost">Its host.</param>
public delegate void CreateTextViewHostCallback(IDifferenceTextViewModel textViewModel, ITextViewRoleSet roles, IEditorOptions options, out System.Windows.FrameworkElement visualElement, out IWpfTextViewHost textViewHost);
