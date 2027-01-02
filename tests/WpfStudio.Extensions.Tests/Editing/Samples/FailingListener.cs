using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Fails each time the lines change.
/// </summary>
[Export(typeof(IWpfTextViewCreationListener))]
[ContentType("text")]
[TextViewRole(PredefinedTextViewRoles.Document)]
internal sealed class FailingListener : IWpfTextViewCreationListener
{
    /// <inheritdoc/>
    public void TextViewCreated(IWpfTextView textView) => textView.LayoutChanged += (_, _) => throw new InvalidOperationException("Not today");
}
