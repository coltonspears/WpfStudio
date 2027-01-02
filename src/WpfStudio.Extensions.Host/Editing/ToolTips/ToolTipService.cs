using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.ToolTips;

/// <summary>
/// Shows tooltips in editors.
/// </summary>
/// <param name="views">Draws what is in them.</param>
[Export(typeof(IToolTipService))]
[method: ImportingConstructor]
internal sealed class ToolTipService(ElementViews views) : IToolTipService
{
    /// <inheritdoc/>
    public IToolTipPresenter CreatePresenter(ITextView textView, ToolTipParameters? parameters = null) =>
        textView is EditorView view
            ? new ToolTipPresenter(view, parameters ?? ToolTipParameters.Default, views)
            : throw new ArgumentException("This is not an editor of WpfStudio.", nameof(textView));
}
