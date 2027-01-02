using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Indents every line by six columns.
/// </summary>
[Export(typeof(ISmartIndentProvider))]
[ContentType("code")]
internal sealed class DeepIndent : ISmartIndentProvider
{
    /// <inheritdoc/>
    public ISmartIndent CreateSmartIndent(ITextView textView) => new SixColumns();

    private sealed class SixColumns : ISmartIndent
    {
        /// <inheritdoc/>
        public int? GetDesiredIndentation(ITextSnapshotLine line) => 6;

        /// <inheritdoc/>
        public void Dispose()
        {
        }
    }
}
