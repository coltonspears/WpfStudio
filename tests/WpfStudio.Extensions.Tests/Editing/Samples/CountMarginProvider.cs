using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Puts the number of characters below the editor.
/// </summary>
[Export(typeof(IWpfTextViewMarginProvider))]
[Name(CountMargin.MarginName)]
[Order(After = PredefinedMarginNames.HorizontalScrollBar)]
[MarginContainer(PredefinedMarginNames.Bottom)]
[ContentType("text")]
[TextViewRole(PredefinedTextViewRoles.Interactive)]
internal sealed class CountMarginProvider : IWpfTextViewMarginProvider
{
    /// <inheritdoc/>
    public IWpfTextViewMargin CreateMargin(IWpfTextViewHost wpfTextViewHost, IWpfTextViewMargin marginContainer) => new CountMargin(wpfTextViewHost.TextView);
}
