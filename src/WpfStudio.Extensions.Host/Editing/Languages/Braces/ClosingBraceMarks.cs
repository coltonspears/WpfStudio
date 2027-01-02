using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text.BraceCompletion.Implementation;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Braces;

/// <summary>
/// Marks the closing braces that can be typed over. Microsoft published this part without what draws the mark on Windows.
/// </summary>
[Export(typeof(IBraceCompletionAdornmentServiceFactory))]
internal sealed class ClosingBraceMarks : IBraceCompletionAdornmentServiceFactory
{
    /// <summary>
    /// The layer of the marks.
    /// </summary>
    [Export]
    [Name(PredefinedAdornmentLayers.BraceCompletion)]
    [Order(After = PredefinedAdornmentLayers.Selection, Before = PredefinedAdornmentLayers.Text)]
    public AdornmentLayerDefinition? Layer { get; init; }

    /// <summary>
    /// The colors.
    /// </summary>
    [Import]
    public required IEditorFormatMapService Formats { get; init; }

    /// <inheritdoc/>
    public IBraceCompletionAdornmentService GetOrCreateService(ITextView textView) => textView.Properties.GetOrCreateSingletonProperty<IBraceCompletionAdornmentService>(
        () => new ClosingBraceMark((EditorView)textView, Formats.GetEditorFormatMap(textView)));
}
