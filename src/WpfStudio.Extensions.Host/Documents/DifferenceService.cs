using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// Compares two files for an extension.
/// </summary>
/// <param name="documents">Shows the comparison.</param>
/// <param name="running">Gives the window.</param>
internal sealed class DifferenceService(IIdeDocuments documents, IRunningDocuments running) : IVsDifferenceService
{
    /// <inheritdoc/>
    public IVsWindowFrame? OpenComparisonWindow(string leftFileMoniker, string rightFileMoniker) => Open(leftFileMoniker, rightFileMoniker, "");

    /// <inheritdoc/>
    public IVsWindowFrame? OpenComparisonWindow2(string leftFileMoniker, string rightFileMoniker, string caption, string Tooltip, string leftLabel, string rightLabel, string inlineLabel, string roles, uint grfDiffOptions) => Open(leftFileMoniker, rightFileMoniker, caption);

    private IVsWindowFrame? Open(string left, string right, string title)
    {
        UiWait.For(() => documents.CompareAsync(left, right, title));

        // The comparison has a window of its own, which extensions can't drive: they get the file it shows, if that is open.
        return running.Find(right)?.Frame;
    }
}
