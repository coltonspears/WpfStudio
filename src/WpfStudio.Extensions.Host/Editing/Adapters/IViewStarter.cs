using Microsoft.VisualStudio.TextManager.Interop;

namespace WpfStudio.Extensions.Host.Editing.Adapters;

/// <summary>
/// Opens an editor for an extension that works with the older form of them.
/// </summary>
internal interface IViewStarter
{
    /// <summary>
    /// Opens the editor.
    /// </summary>
    /// <param name="view">Its older form, which has none yet.</param>
    /// <param name="lines">What it shows.</param>
    /// <param name="flags">What counts in the look.</param>
    /// <param name="look">How it is set up.</param>
    /// <returns>False if WpfStudio doesn't know the text.</returns>
    bool Start(TextViewAdapter view, IVsTextLines lines, TextViewInitFlags flags, INITVIEW look);
}
