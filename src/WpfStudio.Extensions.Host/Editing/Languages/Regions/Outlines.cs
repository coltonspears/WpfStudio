using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Outlining;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Regions;

/// <summary>
/// Lets extensions fold and open parts of each editor.
/// </summary>
[Export(typeof(IOutliningManagerService))]
internal sealed class Outlines : IOutliningManagerService
{
    /// <inheritdoc/>
    public IOutliningManager? GetOutliningManager(ITextView textView) =>
        textView is EditorView view ? view.Properties.GetOrCreateSingletonProperty(() => new Outline(view)) : null;
}
