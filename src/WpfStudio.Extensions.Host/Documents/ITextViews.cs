using Microsoft.VisualStudio.TextManager.Interop;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// The editors of the open documents in their older form.
/// </summary>
internal interface ITextViews
{
    /// <summary>
    /// The editor that the user works in, or null.
    /// </summary>
    IVsTextView? Active { get; }

    /// <summary>
    /// The editors of a file, the first one being the main one.
    /// </summary>
    /// <param name="path">The file.</param>
    IReadOnlyList<IVsTextView> Of(string path);
}
