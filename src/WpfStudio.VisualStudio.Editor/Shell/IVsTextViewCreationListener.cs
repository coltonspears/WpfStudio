using Microsoft.VisualStudio.TextManager.Interop;

namespace Microsoft.VisualStudio.Editor;

/// <summary>
/// Hears of new editors in their older form.
/// </summary>
public interface IVsTextViewCreationListener
{
    /// <summary>
    /// An editor has been made.
    /// </summary>
    void VsTextViewCreated(IVsTextView textViewAdapter);
}
