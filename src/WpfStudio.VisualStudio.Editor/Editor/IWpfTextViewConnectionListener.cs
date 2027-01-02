using System.Collections.ObjectModel;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Hears when an editor begins or stops to show a text.
/// </summary>
public interface IWpfTextViewConnectionListener
{
    /// <summary>
    /// The editor shows more texts.
    /// </summary>
    void SubjectBuffersConnected(IWpfTextView textView, ConnectionReason reason, Collection<ITextBuffer> subjectBuffers);

    /// <summary>
    /// The editor shows fewer texts.
    /// </summary>
    void SubjectBuffersDisconnected(IWpfTextView textView, ConnectionReason reason, Collection<ITextBuffer> subjectBuffers);
}
